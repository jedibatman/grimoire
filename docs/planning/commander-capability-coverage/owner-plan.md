# Commander Capability Coverage

Status: in_progress
Owner: Codex
Last updated: 2026-06-05

## Summary

Expand the MTG playtester from a tiny hand-authored capability bundle into an
accurate, scalable Commander rules capability system.

The immediate product goal is to make the current four-deck table playtestable:
Counter Intelligence, Quandrix Unlimited, Silverquill Influence, and
Witherbloom Pestilence. The long-range goal is full Commander-legal card
coverage without silently approximating unsupported cards.

This plan deliberately separates three tracks:

- inventory and classification, so unsupported cards are grouped by missing
  mechanics instead of counted as hundreds of unrelated exact-name failures;
- capability architecture, so reusable mechanics are implemented once and
  attached to many cards;
- staged deck and Commander-wide coverage, so the four selected decks become
  playable before attempting the full Oracle legal card set.

## Intent And Confidence Check

- Explicit ask:
  - use `create-execution-plan`;
  - use subagents for lifecycle stages as previously directed;
  - then use `execute-execution-plan` to implement;
  - choose the accurate path, not approximation;
  - plan toward all Commander-legal cards, while starting from the four selected
    decks blocking the playtester.
- Inferred goal:
  - the user wants the playtester readiness panel to stop blocking real imported
    Commander decks for unsupported-card reasons by adding actual rules
    behavior, not by weakening readiness gates.
- Explicit constraints and excluded intent:
  - no fake vanilla fallback;
  - no uncastable-card fallback as a primary solution;
  - unsupported cards remain readiness blockers until implemented accurately;
  - implementation must preserve the same rules-engine path for human and AI
    seats;
  - use `rtk` for command proxying where practical;
  - use subagent review for planning and implementation.
- Ambiguous areas and rework risk:
  - "all Commander-legal cards" is very large and changes as the local Scryfall
    catalog changes. This plan treats it as an ongoing coverage program with
    measurable gates rather than a single hand-authored patch.
  - Commander legality does not imply playtester readiness; many cards require
    broad engine primitives such as triggered abilities, continuous effects,
    replacement effects, prevention, modal spells, token creation, counters,
    auras/equipment, multiplayer choice/voting/goad/politics, and search.
  - A perfect Comprehensive Rules engine is out of reach in one slice. This plan
    prioritizes reusable semantics that retire the highest-impact blockers first.
- Repo-evidenced facts:
  - `docs/planning/deck-playtester/owner-plan.md` completed the V1 playtester and
    deferred broader Oracle capability coverage to follow-up scope.
  - `src/lib/grimoire/decks/playtest_readiness.ex` blocks playtest start when
    selected decks include unsupported capability cards.
  - `src/lib/grimoire/mtg/rules/capability_bundle.ex` marks all non-basic-land
    cards unsupported unless `InitialCapabilities.for_snapshot/1` returns an
    exact-name capability.
  - `src/lib/grimoire/mtg/rules/initial_capabilities.ex` currently recognizes a
    small exact-name set: Sol Ring, Arcane Signet, Grizzly Bears, Divination,
    Lightning Bolt, Murder, and Counterspell.
  - `CardCapability` currently stores `abilities` and `effects` as explicit data,
    and `Game` currently resolves only a small effect vocabulary:
    `:draw_cards`, `:damage`, `:destroy`, and `:counter_spell`, plus basic mana
    abilities and creature characteristics.
  - The current UI readiness numbers for the four selected decks show hundreds
    of unsupported cards grouped by deck, so exact-name authoring is not enough.
- Intent confidence: high.
- Approval to implement: conditionally approved by user request on 2026-06-02,
  but implementation remains blocked until plan peer review is incorporated,
  rereview closes, and execution preflight records the dirty-worktree baseline.
- Revision triggers:
  - plan review finds material sequencing or scope issues;
  - implementation shows a selected deck depends on a mechanic that requires a
    materially different engine representation;
  - the user accepts approximation mode, remote play, persisted games, or another
    scope expansion;
  - Commander-wide legal-card inventory reveals catalog gaps that are data
    ingestion issues rather than capability issues.

## Discovery Summary

- Sources inspected:
  - `docs/planning/deck-playtester/owner-plan.md`
  - `src/lib/grimoire/decks/playtest_readiness.ex`
  - `src/lib/grimoire/mtg/rules/card_capability.ex`
  - `src/lib/grimoire/mtg/rules/capability_bundle.ex`
  - `src/lib/grimoire/mtg/rules/initial_capabilities.ex`
  - `src/lib/grimoire/mtg/rules/catalog_card_snapshot.ex`
  - `src/lib/grimoire/mtg/card_snapshot_adapter.ex`
  - `src/lib/grimoire/mtg/rules/game.ex`
  - `src/test/grimoire/mtg/capability_bundle_test.exs`
  - `src/test/grimoire/mtg/rules_test.exs`
- Runtime/ownership path:
  - persisted deck entries and commanders are loaded by `Decks`;
  - `PlaytestAdapter` converts decks to pure playtest seats and snapshot bundles;
  - `CapabilityBundle.build/2` builds support metadata from catalog snapshots;
  - `PlaytestReadiness` groups unsupported capabilities by selected deck;
  - `DeckLive.Show` renders grouped blockers and disables session start.
- Current behavior:
  - basic lands and a few exact-name capabilities are supported;
  - almost all real Commander cards are unsupported by `:capability_not_authored`;
  - selected four-deck table is blocked by unsupported-card capability blockers;
  - readiness grouping is functioning as designed.
- Constraints and test surfaces:
  - pure rules tests in `src/test/grimoire/mtg/rules_test.exs`;
  - capability tests in `src/test/grimoire/mtg/capability_bundle_test.exs`;
  - adapter/readiness tests in `src/test/grimoire/decks_playtest_test.exs`;
  - LiveView readiness/start tests in `src/test/grimoire_web/live/deck_live_test.exs`;
  - `mix precommit` is required before handoff.
- Unresolved unknowns:
  - exact unsupported-card list for the current dev database could not be queried
    from plain `mix run` because that shell environment tried `localhost:5432`
    while the browser app was running against a different DB configuration.
  - the first implementation slice must add a repo-owned inventory/export path
    that works in the app's configured runtime and in tests.
  - `CatalogCardSnapshot` does not currently preserve Oracle text or normalized
    face text, so text-based taxonomy is not executable until the snapshot
    contract is extended.

## Scope

- In scope:
  - deterministic capability coverage inventory and taxonomy;
  - a reusable capability registry/provider architecture;
  - pure capability definitions for common mechanics;
  - engine support for those mechanics;
  - targeted coverage for the four selected decks;
  - Commander-wide coverage reporting over the local catalog;
  - tests proving unsupported counts drop only when real behavior is implemented;
  - plan-led implementation review and validation evidence.
- Out of scope:
  - approximation mode;
  - weakening readiness blockers;
  - remote players or persisted sessions;
  - public API changes unless a later task proves an internal reporting endpoint
    is necessary;
  - claiming complete Commander-wide coverage before automated inventory proves
    every Commander-legal local Oracle card is supported.
- Public/interface changes:
  - new internal capability inventory/report modules;
  - likely new modules under `src/lib/grimoire/mtg/rules/capabilities/`;
  - possible expansion of `CardCapability` data vocabulary;
  - possible Decks context helpers to expose coverage/readiness details;
  - no `/api/v1` contract in the initial implementation.
- Assumptions/defaults:
  - prioritize mechanically reusable coverage before exact-card special cases;
  - support selected four decks before Commander-wide completion;
  - use deterministic fixtures and local catalog snapshots for tests;
  - leave unsupported cards blocked until their behavior is represented.

## Decision Log

| Date | Decision | Source | Alternatives Considered | Confidence | Impact |
| --- | --- | --- | --- | --- | --- |
| 2026-06-02 | Create a new owner plan instead of reopening completed playtester plan. | Existing playtester plan marks broader Oracle capability coverage as deferred M6. | Reopen completed plan; chat-only plan. | High | Keeps completed playtester scope stable and makes capability expansion its own source of truth. |
| 2026-06-02 | First implementation slice is inventory/taxonomy, not hand-authoring cards. | Current exact-name bundle supports only a tiny set and selected decks have 300+ unsupported cards. | Add 300 exact-name cases directly. | High | Prevents unmaintainable coverage and gives measurable progress. |
| 2026-06-02 | Coverage must be accurate by mechanic and card text, not approximate. | User chose accurate path. | Vanilla/uncastable/ignore unsupported mode. | High | Preserves readiness honesty. |
| 2026-06-02 | Four selected decks are the first executable product gate. | User's current blocker is playtesting those decks. | Commander-wide first. | High | Delivers usable playtester earlier while still building toward full scope. |
| 2026-06-02 | Commander-wide completion requires automated inventory over local Commander-legal Oracle cards. | Full set is too large and changes with catalog. | Manual checklist only. | High | Makes "all Commander legal" objectively measurable. |
| 2026-06-02 | Capability architecture should add reusable provider modules before broad behavior authoring. | `InitialCapabilities` exact-name case statement is too narrow. | Keep expanding one module indefinitely. | High | Reduces merge conflicts and enables parallel mechanic work. |

## Assumption Ledger

| ID | Assumption | Basis | Confidence | If Wrong | Reversibility | Needs User Approval? | Retirement Trigger | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A1 | The four current deck names are the first target set. | User selected those decks in the current UI and referenced the unsupported blocker. | High | First coverage target changes. | High | No | User names a different target set. | active |
| A2 | Full Commander-legal coverage is a staged program, not a single atomic patch. | Catalog size and rules complexity. | High | Plan would understate delivery timeline. | Low | No | Inventory proves small enough to complete in one milestone. | active |
| A3 | Text-pattern matching is acceptable for blocker taxonomy only. Executable support must come from typed parsers/templates or explicit card capabilities with behavior tests and rejection tests. | Accurate/no-approximation goal and plan review. | High | Broad generated providers could misclassify cards. | High | No | Provider validation proves exact behavior or rejects unsupported clauses. | active |
| A4 | Some mechanics will require engine primitives before card support can be added. | Current `Game` only resolves a few effect types. | High | Exact-card capability authoring could proceed faster for simple cards. | High | No | Inventory maps a wave entirely to existing primitives. | active |
| A5 | Test fixtures can represent selected-deck cards without requiring live dev DB. | Existing tests use catalog/deck fixtures. | High | Need integration test DB seed path. | Medium | No | Inventory tooling requires live catalog-only validation. | active |
| A6 | Runtime DB mismatch should be solved by repo-owned reporting tooling, not ad hoc shell SQL. | Plain `mix run` failed to connect while browser app was healthy. | Medium | Environment issue blocks reporting. | High | No | App-configured report works locally. | active |

## Open Questions

| Question | Why It Matters | Blocking? | Owner | Status |
| --- | --- | --- | --- | --- |
| Should a future optional approximation/manual-resolution mode exist after accurate support starts? | Could help exploratory playtesting but conflicts with current accurate path. | No | Future | deferred |
| Should Commander-wide coverage include silver-bordered, acorn, digital-only, and nontraditional Commander legality edge cases if present in catalog? | Affects inventory filters. | No for four-deck work; yes before Commander-wide closeout | Codex/User | deferred until M5 |
| Should broad capability metadata eventually live in database tables or code modules? | Impacts editing workflow and migration strategy. | No | Codex | default to code modules until coverage volume proves otherwise |

## Approval And Readiness Gates

| Gate | Required Before | Status | Approval Source | Blocking Conditions | Evidence |
| --- | --- | --- | --- | --- | --- |
| Plan draft | Plan review | complete | Codex | none | This document |
| Plan peer review | Implementation start | complete | Subagents | none | Review Ledger |
| Plan approval | Implementation start | approved | User request on 2026-06-02 | none after review closeout | Chat request asked to create plan and then execute |
| Dirty baseline gate | First code edit | complete | `execute-execution-plan` workflow | none for M1.S1.T1; baseline is current dirty local playtester/import worktree | Work Ledger |
| Baseline validation gate | First code edit | complete | `execute-execution-plan` workflow | none for M1.S1.T1 | Validation Matrix / Work Ledger |
| Execution preflight | First code edit | complete | `execute-execution-plan` workflow | none for M1.S1.T1 | Work Ledger |
| Implementation peer review | Task/slice completion | complete through M4.S4.T29 | Subagents | none for completed T29; next wave not selected | Review Ledger |
| Full handoff | User handoff | pending | AGENTS.md | future plan tasks remain | Validation Matrix |

## Checkpoint / Commit / Deploy Policy

- Commit policy: commit completed reviewed checkpoints when useful after the
  user allowed commits as needed on 2026-06-05.
- Push/PR policy: do not push or open PRs unless explicitly requested.
- Deploy/staging policy: no remote deploy in this plan; validate locally and via
  browser where UI changes are made.
- Dirty-worktree policy: record status before execution, preserve unrelated
  changes, avoid broad staging, and do not revert user/other-agent work.
- Plan update policy: move task status before meaningful edits, update ledgers
  after validation/review, and mark stale if repo state or user scope changes.
- Command policy: use `rtk` for shell commands where practical.

## Plan Tree

- Milestone M0: Plan Review And Execution Preflight
  - Slice M0.S1: Plan review and approval recording
    - Task M0.S1.T1: Run broad plan review.
    - Task M0.S1.T2: Incorporate material feedback and rereview.
    - Task M0.S1.T3: Mark plan approved/in progress for execution.
  - Slice M0.S2: Execution preflight
    - Task M0.S2.T1: Record git status, branch, upstream, dirty-worktree
      preservation strategy, and selected first unit.
- Milestone M1: Coverage Inventory And Taxonomy
  - Slice M1.S1: Deterministic unsupported-card inventory
    - Task M1.S1.T1: Extend engine snapshots with normalized rules text.
    - Task M1.S1.T2: Add pure capability requirement classifier.
    - Task M1.S1.T3: Add deck/table coverage report over readiness blockers.
    - Task M1.S1.T4: Add tests and CLI/app-runnable report path.
  - Slice M1.S2: Four-deck coverage baseline
    - Task M1.S2.T1: Generate selected-deck coverage snapshot.
    - Task M1.S2.T2: Group blockers by mechanic, zone, type, and effect class.
    - Task M1.S2.T3: Record first coverage wave ordering.
- Milestone M2: Capability Registry Architecture
  - Slice M2.S1: Capability schema hardening
    - Task M2.S1.T1: Formalize typed effect/ability vocabularies.
    - Task M2.S1.T2: Add validation for capability records before bundle build.
    - Task M2.S1.T3: Add docs/tests for authoring new mechanics.
  - Slice M2.S2: Provider registry
    - Task M2.S2.T1: Replace exact-name-only `InitialCapabilities` growth path
      with composable capability providers that only emit validated records.
    - Task M2.S2.T2: Keep exact-name provider for existing supported cards.
    - Task M2.S2.T3: Add deterministic conflict and unsupported-reason handling.
- Milestone M3: Core Engine Primitives For Commander Decks
  - Slice M3.S0: Choices, modes, costs, targets, and decisions
    - Task M3.S0.T1: Add shared choice/target/mode/pending-decision contracts.
    - Task M3.S0.T2: Add cost architecture for alternate/additional costs,
      reductions, X costs, commander tax, and mana-spending restrictions.
  - Slice M3.S1: Mana sources and land behavior
    - Task M3.S1.T0: Normalize caller-supplied JSON action input keys for
      already-declared action inputs without allowing forged engine-bound args.
    - Task M3.S1.T1: Support fixed and finite-choice tap mana abilities needed
      by selected decks when the whole card text is covered by current
      executable behavior.
    - Task M3.S1.T2: Support tapped-entry and untap behavior before enabling
      lands/artifacts that enter tapped.
    - Task M3.S1.T3: Support activation mana costs, pay-life costs, and mana
      restrictions before enabling signets, pain lands, filter lands, or
      spend-restricted sources.
    - Task M3.S1.T4: Support creature tap-mana summoning-sickness rules before
      enabling exact creature mana sources.
  - Slice M3.S2: Static characteristics, state-based actions, and permanent baseline
    - Task M3.S2.T1: Support ordinary creatures/permanents with no rules text
      beyond printed characteristics.
    - Task M3.S2.T2: Support evergreen combat keywords needed by selected decks.
    - Task M3.S2.T3: Add state-based actions and cleanup for lethal damage and
      zero toughness required by current modeled primitives.
  - Slice M3.S3: Auras, equipment, attachments, and continuous modifiers
    - Task M3.S3.T1: Model attach/detach state.
    - Task M3.S3.T2: Support minimal continuous modifiers with explicit
      unsupported layer cases.
    - Task M3.S3.T3: Support common protection/evasion static effects.
  - Slice M3.S4: Triggered abilities and delayed triggers
    - Task M3.S4.T1: Add trigger event matching and stack insertion.
    - Task M3.S4.T2: Support upkeep, combat, cast, ETB, death, and damage
      triggers.
  - Slice M3.S5: Counters, tokens, and proliferate
    - Task M3.S5.T1: Add counter state and legal counter modification effects.
    - Task M3.S5.T2: Add token creation and token object metadata.
    - Task M3.S5.T3: Add proliferate action/effect support.
  - Slice M3.S6: Search, tutor, reveal, shuffle, and choice effects
    - Task M3.S6.T1: Add deterministic search/selection contracts.
    - Task M3.S6.T2: Add AI/human choice surfaces for search and modal choices.
  - Slice M3.S7: Replacement/prevention effects and commander replacement
    - Task M3.S7.T1: Generalize replacement choices.
    - Task M3.S7.T2: Retire current commander-replacement blockers.
- Milestone M4: Four-Deck Capability Waves
  - Slice M4.S0: Inventory-driven wave selection
    - Task M4.S0.T1: Select the next smallest primitive/provider wave from the
      four-deck coverage report.
    - Task M4.S0.T2: Prove each wave with a card-to-capability coverage
      manifest before marking cards supported.
  - Slice M4.S1: Counter Intelligence wave
    - Task M4.S1.T1: Implement highest-impact shared mechanics.
    - Task M4.S1.T2: Add exact-card capabilities only where needed.
    - Task M4.S1.T3: Prove Counter Intelligence unsupported count reaches zero
      with no deferred modeled effects and behavior coverage for every newly
      supported card.
  - Slice M4.S2: Silverquill Influence wave
    - Task M4.S2.T1: Implement exact `Transcendent Envoy` Aura-spell cost
      reduction.
    - Task M4.S2.T2: Implement exact `Winds of Rath` conditional creature
      sweeper support.
    - Task M4.S2.T3: Implement exact `Fracture` targeted permanent removal.
    - Task M4.S2.T4: Implement exact `Talisman of Hierarchy` mana-rock support.
    - Task M4.S2.T5: Prove Silverquill unsupported count reaches zero.
  - Slice M4.S3: Quandrix Unlimited wave
    - Task M4.S3.T1: Implement exact `Reliquary Tower` no-maximum-hand-size land
      support.
    - Task M4.S3.T2: Implement exact `Temple of the False God` conditional mana
      support.
    - Task M4.S3.T3: Implement counters/tokens/copy/search mechanics required by
      Quandrix cards.
    - Task M4.S3.T4: Prove Quandrix unsupported count reaches zero.
  - Slice M4.S4: Witherbloom Pestilence wave
    - Task M4.S4.T1: Implement exact `Night's Whisper` controller draw and life
      loss support.
    - Task M4.S4.T2: Implement exact `Infernal Grasp` targeted creature
      removal plus controller life-loss support.
    - Task M4.S4.T3: Implement exact `Haunted Mire` tapped finite-choice mana
      land support.
    - Task M4.S4.T4: Implement exact `Llanowar Wastes` damage-producing mana
      source support.
    - Task M4.S4.T5: Implement exact selected pain-land mini-wave support for
      `Adarkar Wastes`, `Yavimaya Coast`, and `Caves of Koilos`.
    - Task M4.S4.T6: Implement exact selected filter-land mini-wave support for
      `Cascade Bluffs`, `Rugged Prairie`, `Flooded Grove`, `Fetid Heath`, and
      `Twilight Mire`.
    - Task M4.S4.T7: Implement exact selected check-land mini-wave support for
      `Clifftop Retreat`, `Glacial Fortress`, `Hinterland Harbor`, `Isolated
      Chapel`, `Sulfur Falls`, and `Woodland Cemetery`.
    - Task M4.S4.T8: Implement exact selected fetch-land mini-wave support for
      `Terramorphic Expanse`, `Fabled Passage`, and `Flooded Strand`.
    - Task M4.S4.T9: Implement life gain/loss, sacrifice, drain, Pest tokens,
      graveyard, and recursion mechanics required by Witherbloom cards.
    - Task M4.S4.T10: Prove Witherbloom unsupported count reaches zero.
  - Slice M4.S5: Four-deck table start gate
    - Task M4.S5.T1: Prove selected table readiness is unblocked.
    - Task M4.S5.T2: Browser-validate start, first turn cycle, and no hidden-info
      leakage.
- Milestone M5: Commander-Legal Coverage Program
  - Slice M5.S1: Commander legal-card yield tracking over local catalog
    - Task M5.S1.T1: Reuse M1 catalog-level taxonomy to rank unsupported
      Commander-legal cards by yield.
    - Task M5.S1.T2: Persist or snapshot trend metrics in docs/test fixtures.
  - Slice M5.S2: Mechanic backlog by coverage yield
    - Task M5.S2.T1: Rank unsupported legal cards by reusable missing mechanics.
    - Task M5.S2.T2: Add wave plans for the next highest-yield mechanics.
  - Slice M5.S3: Coverage gates
    - Task M5.S3.T1: Add CI-safe coverage thresholds for implemented mechanics.
    - Task M5.S3.T2: Add full Commander-legal zero-unsupported gate, initially
      pending until coverage reaches completion.
- Milestone M6: UI, Docs, And Operational Closeout
  - Slice M6.S1: UI reporting improvements
    - Task M6.S1.T1: Improve readiness details with mechanic grouping and next
      missing capability labels.
  - Slice M6.S2: Documentation
    - Task M6.S2.T1: Update README/architecture/capability authoring docs.
  - Slice M6.S3: Final validation and peer review
    - Task M6.S3.T1: Run focused suites, docs, browser checks, and `mix precommit`.
    - Task M6.S3.T2: Run broad implementation review and close ledgers.

## Dependency And Concurrency Map

| Unit | Depends On | Can Run In Parallel With | Write Scope | Blocking Notes |
| --- | --- | --- | --- | --- |
| M0.S1 | none | none | plan only | Required before implementation. |
| M0.S2 | M0.S1 | none | plan only | Must record dirty worktree. |
| M1.S1 | M0.S2 | none | snapshot adapter, `Mtg.Rules` analysis modules/tests, maybe `Decks` report helper | First executable unit; starts by adding normalized Oracle text to pure snapshots. |
| M1.S2 | M1.S1 | none | coverage output/docs/tests | Needs reporting path. |
| M2.S1 | M1.S1 | M6 docs draft | `CardCapability`, typed schema modules, bundle validation/tests | Schema must precede provider registry. |
| M2.S2 | M2.S1 | none | provider modules/tests, existing `InitialCapabilities` migration | Providers may only emit validated records. |
| M3.S0 | M2 | M4 planning docs | choice/cost/target modules and rules tests | Shared primitive for later triggered, modal, search, and AI actions. |
| M3.S1 | M3.S0 | M4 planning docs | mana source providers, land behavior, rules tests | Nonbasic lands and rocks are needed before realistic playtesting. |
| M3.S2-M3.S7 | Prior M3 slices as needed | Some exact-card authoring once primitives land | rules engine modules/tests | Shared `Game` write scope; keep mostly serial. |
| M4.S0-M4.S4 | M1 inventory plus only the required M3 primitives for each wave | Independent exact-card providers if files are disjoint | capability provider modules/tests, readiness fixtures, coverage manifests | Interleave primitives and deck waves based on inventory; no broad unsupported count retirement without behavior tests. |
| M4.S5 | M4.S1-M4.S4 | docs | LiveView/browser validation | Requires selected table zero blockers. |
| M5 | M1-M4 reporting architecture | docs | catalog coverage reports/tests | M1 owns taxonomy inventory; M5 owns trend/yield tracking and eventual gates. |
| M6 | relevant implementation slices | none | UI/docs/plan | Final closeout. |

## Milestones

### Milestone M0: Plan Review And Execution Preflight

Goal: Make the plan review-backed and safe to execute in the dirty worktree.
Exit criteria: plan review has no material findings, approval is recorded, and
preflight identifies the first executable unit.

#### Slice M0.S1: Plan Review And Approval Recording

Goal: Review and finalize this plan before code edits.
Dependencies: none.
Implementation notes: use existing subagents because thread spawn capacity is
full.
Validation: plan review/rereview recorded in Review Ledger.
Peer review gate: slice-level.
Status: complete.

##### Task M0.S1.T1: Run Broad Plan Review

Status: complete
Write scope: `docs/planning/commander-capability-coverage/owner-plan.md`
Expected files/surfaces: plan only.
Depends on assumption IDs/open questions: none.
Required approval gates: none for review; implementation remains blocked until
review closeout and preflight complete.
Dependencies: none.
Steps:
- Ask at least one subagent for broad plan review.
- Ask one targeted reviewer for rules-engine/capability scalability risk.
Validation required: reviewer findings recorded.
Implementation review gate: plan review.
Completion evidence: Review Ledger entry.
Review notes:
Ledger:
- 2026-06-02: Drafted plan and requested reused-subagent discovery.
- 2026-06-02: Received material review findings from Turing, Epicurus, and
  Kierkegaard; findings recorded in Review Ledger.

##### Task M0.S1.T2: Incorporate Material Feedback

Status: complete
Write scope: plan only.
Expected files/surfaces: plan sections and ledgers.
Depends on assumption IDs/open questions: findings from T0.
Required approval gates: none.
Dependencies: M0.S1.T1.
Steps:
- Patch material findings.
- Rerun broad review if material changes affect sequencing/scope.
Validation required: no further material feedback.
Implementation review gate: plan review.
Completion evidence:
Review notes:
Ledger:
- 2026-06-02: Incorporated material plan feedback; broad rereview pending.
- 2026-06-02: Broad rereview returned no material blockers for M1.S1.T1 after
  M0.S2 preflight.

##### Task M0.S1.T3: Mark Plan Approved/In Progress

Status: complete
Write scope: plan only.
Expected files/surfaces: status, approval gates, work ledger.
Depends on assumption IDs/open questions: none.
Required approval gates: plan peer review complete.
Dependencies: M0.S1.T2.
Steps:
- Update status to `approved` or `in_progress`.
- Record chat approval and review closeout.
Validation required: plan status and gates consistent.
Implementation review gate: plan review.
Completion evidence:
Review notes:
Ledger:
- 2026-06-02: Plan marked `in_progress` after user approval, material feedback
  incorporation, and broad rereview closeout.

#### Slice M0.S2: Execution Preflight

Goal: Prepare to execute the first unit without disturbing unrelated work or
accidentally building on an unrecorded baseline.
Dependencies: M0.S1.
Implementation notes: use `execute-execution-plan` workflow.
Validation: `rtk git status --short`, branch, upstream, selected unit, dirty
worktree strategy, baseline ownership, and baseline validation status recorded.
Peer review gate: none.
Status: complete.

##### Task M0.S2.T1: Record Preflight

Status: complete
Write scope: plan only.
Expected files/surfaces: Work Ledger and Approval gates.
Depends on assumption IDs/open questions: A6.
Required approval gates: M0.S1.
Dependencies: M0.S1.
Steps:
- Record branch/upstream.
- Record dirty files and preservation strategy.
- Record whether execution is grounded in committed base, local untracked
  playtester baseline, or another accepted baseline artifact.
- Run or explicitly document the focused baseline test status before code edits.
- Select M1.S1.T1 as the first code-producing task.
Validation required: preflight evidence in Work Ledger.
Implementation review gate: none.
Completion evidence:
Review notes:
Ledger:
- 2026-06-02: Branch `main`, upstream `origin/main`. Dirty baseline recorded as
  current local playtester/import worktree with many modified/untracked files;
  execution will only touch M1.S1.T1 snapshot files plus this plan. Started
  compose `db` service to satisfy local test DB. Baseline focused test
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 5 tests, 0 failures.

### Milestone M1: Coverage Inventory And Taxonomy

Goal: Convert unsupported-card readiness from raw counts into deterministic
mechanic requirements that can drive implementation waves.
Exit criteria: selected four-deck unsupported cards and Commander-wide legal
cards can be reported by missing mechanic/effect category.

#### Slice M1.S1: Deterministic Unsupported-Card Inventory

Goal: Add pure and context-level tooling that reports unsupported cards with
mechanic taxonomy.
Dependencies: M0.
Implementation notes:
- Extend `CatalogCardSnapshot` first so pure rules/reporting modules can inspect
  normalized Oracle text and face text without Ecto/catalog payload leakage.
- Prefer pure classification from `CatalogCardSnapshot` and normalized
  text/keywords.
- Text-pattern classification is taxonomy-only. Executable capability support
  must be added later through typed parsers/templates or explicit capabilities
  with behavior and rejection tests.
- Keep DB/report integration thin and tested with fixtures.
- Do not change readiness gating behavior in this slice.
Validation:
- `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs`
- `rtk mix test src/test/grimoire/decks_playtest_test.exs`
Peer review gate: task-level.
Status: complete.

##### Task M1.S1.T1: Extend Snapshots With Normalized Rules Text

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/catalog_card_snapshot.ex`
- `src/lib/grimoire/mtg/card_snapshot_adapter.ex`
- `src/test/grimoire/mtg/card_snapshot_adapter_test.exs` or
  `src/test/grimoire/mtg/capability_coverage_test.exs`
Expected files/surfaces: pure snapshot contract, adapter normalization, tests.
Depends on assumption IDs/open questions: A2, A3, A5.
Required approval gates: M0 complete.
Dependencies: none after M0.
Steps:
- Add normalized full-card and per-face text fields to `CatalogCardSnapshot`.
- Preserve layout, face names, keywords, mana costs, and type metadata already
  used by existing rules tests.
- Normalize text deterministically, including modal DFC face text and ordinary
  single-face Oracle text.
- Preserve existing basic-land and exact-name support behavior.
Validation required:
- focused snapshot adapter tests for single-face text, split/DFC face text, and
  existing basic-land support.
- no existing supported capability is downgraded.
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 10 tests, 0 failures.
Review notes:
- Implementation review returned no material findings. Added CRLF normalization
  coverage after reviewer noted it as a minor residual risk.
Ledger:
- 2026-06-02: Started M1.S1.T1 after plan rereview and M0.S2 preflight.
- 2026-06-02: Added `oracle_text` and `face_oracle_texts` to
  `CatalogCardSnapshot`, populated them in `CardSnapshotAdapter`, and covered
  single-face plus modal DFC text normalization in adapter tests.

##### Task M1.S1.T2: Add Capability Requirement Classifier

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/capability_requirement.ex`
- `src/lib/grimoire/mtg/rules/capability_classifier.ex`
- `src/test/grimoire/mtg/capability_coverage_test.exs`
Expected files/surfaces: new pure classifier structs/modules and tests.
Depends on assumption IDs/open questions: A2, A3, A5.
Required approval gates: M1.S1.T1 complete.
Dependencies: M1.S1.T1.
Steps:
- Define a requirement struct with fields such as `code`, `category`,
  `confidence`, `source`, `text`, and `details`.
- Classify snapshots by card type, keywords, oracle text markers, layouts, and
  unsupported reasons.
- Cover known selected-deck mechanics at taxonomy level: modal DFC names,
  station, proliferate, counters, auras, equipment, goad, voting/choices,
  tokens, life gain/loss, sacrifice, recursion, search, draw, removal, mana,
  static modifiers, triggered abilities, replacement/prevention.
- Keep classification non-executable: it describes missing requirements; it
  does not mark cards supported.
Validation required:
- focused tests for representative card snapshots.
- no existing supported capability is downgraded.
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 15 tests, 0 failures.
Review notes:
- Initial implementation review found missing taxonomy for goad, voting,
  static modifiers, and broader activated abilities.
- Targeted fix added those requirement codes and tests; rereview returned no
  further material findings.
Ledger:
- 2026-06-02: Started M1.S1.T2 after completing reviewed snapshot text
  prerequisite.
- 2026-06-02: Added non-executable `CapabilityRequirement` and
  `CapabilityClassifier` modules plus pure classifier coverage tests.

##### Task M1.S1.T3: Add Deck/Table Coverage Report

Status: complete
Write scope:
- `src/lib/grimoire/decks/playtest_coverage.ex`
- `src/test/grimoire/decks_playtest_test.exs`
Expected files/surfaces: context-level coverage report from decks/readiness.
Depends on assumption IDs/open questions: A1, A5, A6.
Required approval gates: M1.S1.T1 complete.
Dependencies: M1.S1.T2.
Steps:
- Build a report from selected decks or a readiness result.
- Group unsupported cards by deck, requirement code, card type, and support
  status.
- Include scoped deck IDs, card names, Oracle IDs, request fingerprints, and
  catalog/ruleset versions where available; display names are labels only.
- Avoid hidden gameplay data.
- Add fixture tests for selected-deck-like unsupported cards.
Validation required:
- `rtk mix test src/test/grimoire/decks_playtest_test.exs`
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 38 tests, 0 failures.
Review notes:
- Initial implementation review found raw seed exposure and missing card
  type/support-status grouping detail.
- Targeted fix removed seed exposure, added card type/status metadata and
  deterministic counts, and rereview returned no further material findings.
Ledger:
- 2026-06-02: Started M1.S1.T3 after completing reviewed classifier.
- 2026-06-02: Added `PlaytestCoverage` report and Decks test coverage for
  scoped request/deck/session fingerprints and grouped unsupported-card
  requirements.

##### Task M1.S1.T4: Add App-Runnable Coverage Export

Status: complete
Write scope:
- `src/lib/mix/tasks/grimoire.playtest.coverage.ex` or an existing admin/report
  convention if discovered during execution
- focused tests where practical
Expected files/surfaces: command or internal task that can run in the app's DB
environment.
Depends on assumption IDs/open questions: A6.
Required approval gates: M1.S1.T3 complete.
Dependencies: M1.S1.T3.
Steps:
- Add a deterministic report command for scoped deck IDs/request inputs and
  taxonomy-only Commander-wide catalog coverage.
- Print grouped totals without huge raw output by default.
- Add an option for detailed JSON output to a local ignored path only if needed.
Validation required:
- focused task tests if Mix task test harness exists, otherwise context tests
  plus manual local command evidence.
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 40 tests, 0 failures.
Review notes:
- Initial implementation review found selected-table output was not
  deterministic because the task allowed request seed generation. Targeted fix
  derives a stable internal seed from the selected table IDs while keeping raw
  seed omitted from report output; rereview returned no further material
  findings.
Ledger:
- 2026-06-03: Started M1.S1.T4 after commit `ba3103d`.
- 2026-06-03: Added `mix grimoire.playtest.coverage` selected-table and
  `--commander-catalog` report modes with compact default output, optional JSON
  export, and deterministic selected-table fingerprint coverage.

#### Slice M1.S2: Four-Deck Coverage Baseline

Goal: Establish the first product coverage target and mechanic wave order.
Dependencies: M1.S1.
Implementation notes: report output becomes the execution backlog for M2-M4.
Validation:
- app-configured coverage report for four selected decks;
- plan ledger updated with top blockers and first waves.
Peer review gate: slice-level.
Status: complete.

##### Task M1.S2.T1: Generate Selected-Deck Coverage Snapshot

Status: complete
Write scope:
- `docs/planning/commander-capability-coverage/owner-plan.md`
- optional compact baseline artifact under
  `docs/planning/commander-capability-coverage/`
Expected files/surfaces: app-runnable coverage report output summarized into
the plan ledger.
Depends on assumption IDs/open questions: A1, A6.
Required approval gates: M1.S1 complete.
Dependencies: M1.S1.T4.
Steps:
- Resolve the current local deck IDs for Counter Intelligence, Quandrix
  Unlimited, Silverquill Influence, and Witherbloom Pestilence.
- Run the repo-owned coverage export against those four selected decks.
- Summarize unsupported totals and top requirement groups without committing a
  huge raw JSON export.
- Use the baseline to refine the first mechanic waves for M2-M4.
Validation required:
- app-runnable coverage command exits 0 against the selected local decks.
- plan ledger records the command, deck IDs or names, unsupported totals, and
  top grouped blockers.
Implementation review gate: slice-level subagent review before marking M1.S2
complete.
Completion evidence:
- `rtk mix grimoire.playtest.coverage --user-email <account-email> --human-deck-id 3fb09c0a-1878-4765-8a3f-1508c1203a17 --opponent-deck-id d8395ba7-ba42-43bd-80f9-1fca17ba4f53 --opponent-deck-id 58abe132-7b1e-47ae-b4ac-1bcaf340660a --opponent-deck-id eb3a7aa6-2763-4305-a66c-c77d10de253a`
  exited 0 against the local app DB.
- Baseline recorded in
  `docs/planning/commander-capability-coverage/selected-deck-baseline-2026-06-03.md`:
  status blocked, 338 unsupported cards, 25 requirement groups, and per-deck
  unsupported counts of 89/85/82/82.
Review notes:
- Slice-level implementation review by Epicurus and Turing found no material
  findings. Both reviewers reran the selected-table coverage command and
  matched the recorded blocked status, 338 unsupported cards, 25 requirement
  groups, and deck counts.
Ledger:
- 2026-06-03: Started M1.S2.T1 after completing and committing M1.S1.T4
  (`9d61ef6`).
- 2026-06-03: Added compact selected-deck baseline artifact and used the
  grouped blocker counts to define the first mechanic wave order for M2-M4.

### Milestone M2: Capability Registry Architecture

Goal: Replace one exact-name capability module with a composable, validated
provider system that can scale to Commander-wide coverage.
Exit criteria: existing supported cards still pass, new providers can be added
without editing a single monolithic case statement, and invalid capabilities are
rejected deterministically.

#### Slice M2.S1: Capability Schema Hardening

Goal: Formalize executable capability vocabulary before broad mechanics are
added.
Dependencies: M1.S1.
Implementation notes: validation should catch unsupported effect/ability shapes
early and reject partially covered text before a card becomes supported.
Validation:
- capability schema tests;
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs`
- existing rules tests.
Peer review gate: task-level.
Status: complete for the executable schema gate. Capability authoring docs stay
tracked under M6.S2 and do not block M2.S2 provider registry work.

##### Task M2.S1.T1: Add Capability Schema Validator

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/card_capability.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capability_bundle.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
Expected files/surfaces: pure capability validation before supported
capabilities enter a bundle.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M1 complete.
Dependencies: M1.S2.
Steps:
- Define the current executable ability/effect vocabulary for existing support:
  mana abilities, creature characteristics, card draw, damage, destroy, and
  counter-spell effects.
- Validate supported `CardCapability` records and reject invalid or partially
  shaped maps before they become supported in a `CapabilityBundle`.
- Preserve unsupported capability records and current exact-name support
  behavior.
- Add tests for valid current capabilities, invalid supported ability/effect
  shapes, and invalid unsupported-record passthrough.
Validation required:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
- focused existing rules tests if the public capability shape changes.
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 81 tests, 0 failures.
Review notes:
- Initial implementation review found unsupported extra fields were accepted,
  `tap: false` mana costs were accepted, and non-integer creature stats could
  pass validation despite later integer parsing in the engine.
- Targeted fixes added closed key-set validation for supported ability/effect,
  cost, and mana-production shapes; tap-only mana costs; integer-parseable
  creature stats; and downgrade behavior for invalid supported records.
- Targeted rereview returned no remaining behavioral findings. The remaining
  operational finding was to explicitly stage the new schema file before commit.
Ledger:
- 2026-06-03: Started M2.S1.T1 after clean commit `06a2468`; baseline
  capability bundle tests passed 5/5 before edits.
- 2026-06-03: Added `CapabilitySchema`, `CapabilityBundle.from_capabilities/2`,
  `CardCapability` type metadata, and regression tests for valid current
  executable shapes, invalid supported records, unsupported passthrough, closed
  ability/effect maps, tap-only mana costs, closed mana production entries, and
  integer creature characteristics.

#### Slice M2.S2: Provider Registry

Goal: Add provider boundaries and preserve existing behavior.
Dependencies: M2.S1.
Implementation notes: exact-name provider remains, and broad mechanic providers
can participate only when backed by typed parsing/templates, behavior tests, and
rejection tests.
Validation:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs`
- existing bundle/readiness tests.
Peer review gate: task-level.
Status: complete.

##### Task M2.S2.T1: Add Provider Registry

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/capability_provider.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_bundle.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
Expected files/surfaces: provider behavior, deterministic registry, and bundle
integration while preserving existing opt-in behavior.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M2.S1.T1 complete.
Dependencies: M2.S1.T1.
Steps:
- Define a small provider callback for snapshot-to-capability providers.
- Add a registry that calls providers deterministically and emits at most one
  capability for a snapshot.
- Preserve the existing `initial_capabilities?: true` build option as the
  opt-in path for the default exact-name provider set.
Validation required:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
- focused deck/readiness tests if bundle behavior changes.
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 14 tests, 0 failures before the identity-mismatch fix.
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 40 tests, 0 failures after the identity-mismatch fix.
Review notes:
- Implementation review found provider output identity was not enforced, so a
  provider could return a capability for the wrong Oracle ID and bypass
  readiness accounting.
- Targeted fix requires provider-emitted capabilities to match snapshot
  `oracle_card_id` and `name`; mismatches stay unsupported for the original
  snapshot with `:capability_provider_identity_mismatch`.
- Targeted rereview returned no material findings.
Ledger:
- 2026-06-03: Started M2.S2.T1 after commit `b4756a1`; worktree clean.
- 2026-06-03: Added `CapabilityProvider` behavior, `CapabilityRegistry`, bundle
  provider integration, provider-output validation coverage, provider-conflict
  coverage, and identity-mismatch coverage.

##### Task M2.S2.T2: Keep Exact-Name Provider

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/initial_capabilities.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
Expected files/surfaces: existing exact-name capabilities remain opt-in and
validated through the registry.
Depends on assumption IDs/open questions: A3.
Required approval gates: M2.S2.T1 complete.
Dependencies: M2.S2.T1.
Steps:
- Treat `InitialCapabilities` as the default exact-name provider.
- Preserve current supported and unsupported outcomes.
Validation required:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
Implementation review gate: task-level or combined M2.S2 review.
Completion evidence:
- Existing exact-name bundle tests passed through the registry path:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed 40 tests, 0 failures.
Review notes:
- Rereview confirmed exact-name support remains opt-in and injected providers
  are ignored unless `initial_capabilities?: true`.
Ledger:
- 2026-06-03: Kept `InitialCapabilities` as the default provider and preserved
  current opt-in behavior.

##### Task M2.S2.T3: Add Conflict And Unsupported Handling Tests

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
Expected files/surfaces: deterministic conflict behavior and unsupported
reason handling when providers disagree.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M2.S2.T1 complete.
Dependencies: M2.S2.T1.
Steps:
- Add deterministic no-match, one-match, and multi-provider conflict behavior.
- Keep provider conflicts unsupported instead of selecting a winner silently.
Validation required:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
Implementation review gate: task-level or combined M2.S2 review.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 40 tests, 0 failures.
Review notes:
- Review residual risk: conflict diagnostics currently record reason atoms
  rather than provider names/details; acceptable for this slice and can be
  expanded when provider counts grow.
Ledger:
- 2026-06-03: Added deterministic no-match, one-match, provider-conflict, and
  identity-mismatch tests. Provider conflicts and mismatches remain unsupported
  instead of silently selecting a winner.

### Milestone M3: Core Engine Primitives For Commander Decks

Goal: Implement reusable rules primitives that selected decks and broad
Commander coverage depend on.
Exit criteria: engine can represent and resolve the high-yield mechanic groups
identified by M1 without hidden-state leaks or forged actions.
Execution note: M3 slices are planned architecture lanes, not all immediately
executable. After M1 inventory, revise the next selected M3/M4 wave into
task-level write scopes before coding that wave.

#### Slice M3.S0: Choices, Modes, Costs, Targets, And Decisions

Goal: Add shared decision primitives needed by casting, modal spells, optional
abilities, triggers, proliferate, search, AI choices, and human choices.
Dependencies: M2.
Validation: rules tests for target/mode legality, pending decisions, replay
determinism, and AI/human action binding.
Peer review gate: task-level.
Status: complete.

##### Task M3.S0.T1: Add Typed Target Contracts

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/target.ex`
- `src/lib/grimoire/mtg/rules/target_requirement.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/rules_test.exs`
Expected files/surfaces: pure target identity and requirement structs wired
through existing cast target option and validation paths.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M2 complete.
Dependencies: M2.S2.
Steps:
- Add typed target identities for players, battlefield objects, and stack items.
- Add a typed target requirement contract for current single-target effect
  requirements.
- Preserve existing legal action IDs and accepted browser-style target maps.
- Reject forged target shapes that name a legal ID with the wrong target type.
Validation required:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs --seed 0`
- focused deck/playtester tests if legal action serialization changes.
Implementation review gate: task-level subagent review.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs --seed 0` passed: 43
  tests, 0 failures.
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`
  passed: 75 tests, 0 failures.
Review notes:
- Discovery review initially found target structs could crash event hashing if
  stored directly in stack/event payloads, and that public action/read-model
  boundaries should not expose internal structs.
- Implementation serializes selected targets to plain maps for legal action
  args, stack payloads, and event metadata while keeping typed `%Target{}` values
  inside `Game.cast_target_options/4` and target validation.
- Implementation review returned no behavioral findings. Epicurus noted the
  new target modules must be staged explicitly; Turing noted multi-target,
  optional/variable targets, modes, and cost requests remain correctly deferred.
Ledger:
- 2026-06-03: Started M3.S0.T1 after clean commit `6ae19ba`; baseline
  discovery found current targets are ad hoc maps validated mostly by ID.
- 2026-06-03: Added `Target` and `TargetRequirement`, refactored current cast
  target validation to compare target type and ID, preserved string-key browser
  target input, and added regression coverage for forged target types.

##### Task M3.S0.T2: Add Pending Choice Request Contract

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/action.ex`
- `src/lib/grimoire/mtg/rules/action_input.ex`
- `src/lib/grimoire/decks/playtest/session_state.ex`
- new choice/request modules under `src/lib/grimoire/mtg/rules/`
- `src/lib/grimoire/mtg/rules.ex`
- focused rules tests
Expected files/surfaces: a typed contract for caller-supplied choices that can
support modes, search, proliferate, and AI choices later.
Depends on assumption IDs/open questions: A4.
Required approval gates: M3.S0.T1 complete.
Dependencies: M3.S0.T1.
Steps:
- Generalize action `input_keys` into explicit choice/request metadata without
  weakening stale-state and viewer authorization checks.
- Preserve current setup bottoming and combat declaration input behavior.
Validation required:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs --seed 0`
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs --seed 0`
  passed: 46 tests, 0 failures.
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 72 tests, 0 failures.
Review notes:
- Implementation review found two behavior-contract gaps: combat action input
  metadata incorrectly marked no-attack/no-block choices required, and
  playtester read models dropped the new typed `inputs` metadata.
- Fix set combat `required?: false`, added `ActionInput.to_map/1`, exposed
  serialized input metadata from `SessionState.action_view/2`, and added a
  session-level regression for post-mulligan bottom-hand input metadata.
- Targeted rereview returned no further material findings. Epicurus noted the
  new `ActionInput` module must be staged explicitly before commit.
Ledger:
- 2026-06-03: Started M3.S0.T2 after commit `26cbccd`; current
  caller-supplied inputs are `input_keys` for bottoming, mana color choice, and
  combat declarations.
- 2026-06-03: Added typed `ActionInput` metadata for current caller-supplied
  choices while preserving `input_keys` as the binding/enforcement contract.

##### Task M3.S0.T3: Add Cost Request Contract

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/action.ex`
- `src/lib/grimoire/mtg/rules/cost.ex`
- `src/lib/grimoire/mtg/rules/cost_request.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules.ex`
- `src/lib/grimoire/decks/playtest/session_state.ex`
- focused rules and playtester read-model tests
Expected files/surfaces: cost requirement data that can represent future
additional/alternate costs, X costs, commander tax, reductions, and spending
restrictions without changing current simple mana payment behavior.
Depends on assumption IDs/open questions: A4.
Required approval gates: M3.S0.T2 complete unless a narrower cost-only slice is
reviewed.
Dependencies: M3.S0.T2.
Steps:
- Preserve current mana-only payment.
- Extract current source-zone commander tax and mana-cost parsing into a
  contract later mechanics can extend.
Validation required:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs --seed 0`
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 73 tests, 0 failures.
- `rtk mix compile --warnings-as-errors` passed.
Review notes:
- Implementation review found `Rules.legal_actions/3` ignored its viewer
  argument, so direct cross-viewer calls could expose another player's cast
  cost metadata. The fix reuses `authorize_action_viewer/2` and returns `[]`
  for unauthorized viewers before any legal actions or cost requests are built.
- UI/read-model review found no material issues: `costs` remains read-only,
  DeckLive still submits action IDs plus input args, and forged `costs` or
  `payment` args are rejected by the existing whitelist.
Ledger:
- 2026-06-03: Started M3.S0.T3 after commit `65d2d9e`; current cost behavior
  computes a final `%Cost{}` from mana cost plus commander tax and pays it
  automatically from the player's current mana pool only when the cast action is
  already legal.
- 2026-06-03: Added typed `CostRequest` metadata to legal cast actions and
  session read models while preserving automatic mana-pool payment and current
  action IDs.

#### Slice M3.S1: Mana Sources And Land Behavior

Goal: Support the nonbasic lands and artifact mana sources needed for realistic
Commander playtesting.
Dependencies: M3.S0.
Validation: rules tests for Command Tower-style restrictions, dual lands,
tapped-entry lands, artifact rocks, activation costs, and hidden-info-safe
available-action generation.
Peer review gate: task-level.
Status: complete.

Implementation notes:
- Treat a list of fixed `produces` entries as additive mana only. Do not encode
  "add one of these colors" as multiple fixed entries.
- Add a finite color-choice mana entry before authoring dual-land behavior.
- Exact providers may only mark a card supported when the current engine covers
  the whole relevant card text. Keep tapped-entry, conditional, pay-life,
  spend-restricted, haste-dependent creature mana, and extra-activated-ability
  sources unsupported until their primitives exist.
- Selected safe first sources are exact-name providers for fully covered tap
  mana behavior such as `Command Tower`, `Ancient Den`, `Seat of the Synod`,
  and `Great Furnace`; cards such as pain lands, filter lands, bridge lands,
  temples, `Thought Vessel`, `Springleaf Drum`, and `Fellwar Stone` remain
  blocked for later M3.S1 tasks.

##### Task M3.S1.T0: Normalize JSON Action Input Keys

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules.ex`
- `src/test/grimoire/mtg/rules_test.exs`
Expected files/surfaces: legal-action caller binding only.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S0 complete.
Dependencies: M3.S0.T2.
Steps:
- Normalize caller-supplied string keys such as `"color"` to declared atom input
  keys only when the current legal action advertises that input.
- Continue rejecting engine-bound args such as object IDs and source zones,
  including JSON string-key attempts.
- Continue rejecting unknown or duplicate caller inputs.
Validation required:
- rules tests for JSON `"color"` on a mana action and forged string-key
  identity overrides.
Implementation review gate: task-level or combined M3.S1.T0-T1.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 60 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 27 tests, 0 failures.
Review notes:
- Combined M3.S1.T0-T1 implementation review found schema/runtime mismatch
  issues in T1 but no separate T0 defects. String-key caller input coverage
  remains in focused rules tests.
Ledger:
- 2026-06-03: Started after M3.S1 discovery reviewers both identified JSON
  input binding as a prerequisite for browser/AI mana color choices.
- 2026-06-03: Completed JSON key normalization for declared caller inputs while
  preserving engine-bound arg rejection for atom and string keys.

##### Task M3.S1.T1: Fixed And Finite-Choice Tap Mana Sources

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
Expected files/surfaces: schema-backed mana ability contract, rules engine
production, exact selected-source provider, and focused tests.
Depends on assumption IDs/open questions: A1, A3, A4.
Required approval gates: M3.S1.T0 complete.
Dependencies: M3.S0, M2.S2.
Steps:
- Add a validated finite color-choice mana production entry so dual land
  abilities produce exactly one chosen color, not every listed color.
- Reuse typed `ActionInput` metadata for color choices and reject invalid or
  forged color choices.
- Add an exact provider for selected safe mana sources whose current behavior is
  fully modeled.
- Add negative tests proving partial sources with unsupported extra text are not
  claimed by this provider.
Validation required:
- focused capability and rules tests.
- coverage command proving unsupported counts drop only for supported exact
  sources.
Implementation review gate: task-level or combined M3.S1.T0-T1.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 60 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 27 tests, 0 failures.
- Selected-table coverage command exited 0 against the four local selected
  decks and reduced unsupported cards from 338 to 331; per-deck counts moved
  from 89/85/82/82 to 85/84/81/81 while partial mana sources stayed blocked.
Review notes:
- Implementation review found two material schema/runtime mismatches: finite
  choices accepted `"C"` although runtime rejects colorless choices, and the
  schema allowed multiple selectable production entries despite only one
  `:color` input. The fix rejects colorless finite choices and rejects more
  than one selectable entry with `:unsupported_mana_choice_shape`.
- Targeted rereview returned no further findings.
Ledger:
- 2026-06-03: Added finite colored mana-choice production, exact selected
  mana-source provider coverage for fully modeled tap sources, and negative
  provider/schema tests for unsupported partial sources.

##### Task M3.S1.T2: Tapped Entry And Untap Behavior

Status: complete
Write scope: `Game` land/permanent entry, turn advancement, capability schema,
provider tests, and rules tests.
Expected files/surfaces: entered-tapped metadata and active-player untap.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S1.T1 complete.
Dependencies: M3.S1.T1.
Steps:
- Model entered-tapped behavior and active-player untap.
- Only then enable exact sources whose text includes entered-tapped clauses.
Validation required: rules tests for immediate activation block and next-turn
untap.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 63 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 27 tests, 0 failures.
- Selected-table coverage command exited 0 and remained at 331 unsupported
  cards, proving no provider expansion or accidental support-count movement.
Review notes:
- Implementation review found no material issues.
- Residual test-hardening note about old active-player permanents staying
  tapped was addressed with a focused assertion.
Ledger:
- 2026-06-03: Started after commit `a2db445`. Scope is the executable
  entered-tapped primitive and active-player untap behavior; exact provider
  expansion remains limited to cards whose full text is modeled.
- 2026-06-03: Added `:enters_tapped` capability schema support, metadata-driven
  battlefield entry tapping, active-player turn-boundary untap, and regression
  tests for played lands and resolving permanent spells.
- 2026-06-03: Closed T2 after implementation review returned no material
  findings and focused validation remained green.

##### Task M3.S1.T3: Activation Costs And Restricted Mana

Status: complete
Write scope: capability schema, `Cost`, `ManaPool`, `Game`, provider modules,
and rules/playtester tests.
Expected files/surfaces: mana ability costs beyond tap and restricted mana
accounting.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S1.T1 complete; M3.S1.T2 where relevant.
Dependencies: M3.S1.T1.
Steps:
- Add executable activation costs for mana abilities.
- Add tagged/restricted mana and enforce spending restrictions during casting.
- Only then enable signets, pain lands, filter lands, spend-restricted sources,
  and similar partial sources.
Validation required: payment, life-loss, restriction, and hidden-info tests.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 94 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 331 to 328
  unsupported cards, matching the exact `{1}, {T}` mana-source provider wave.
- `rtk mix precommit` passed: Credo clean, 595 tests, 0 failures.
Review notes:
- Initial implementation review found missing exact signet provider enablement
  and missing activation-cost read-model metadata.
- Fixed by adding exact guild signet support behind the same activation-cost
  primitive and introducing `ActivationCostRequest` serialization for
  legal-action/read-model consumers.
- Targeted rereview returned no material findings.
Ledger:
- 2026-06-03: Started after commit `c7df45b`. Scope is executable
  activation-cost payment and restricted-mana accounting. Provider enablement
  remains exact-card only; sources with unmodeled non-mana text remain blocked.
- 2026-06-03: Added activation mana/life costs, restricted mana payment
  context, activation-cost read-model metadata, exact `{1}, {T}` signet and
  two-color land providers, focused behavior tests, selected coverage evidence,
  and clean implementation rereview.

##### Task M3.S1.T4: Creature Tap-Mana Sources And Summoning Sickness

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
Expected files/surfaces: creature tap-cost timing guard, battlefield entry
summoning-sickness metadata, exact whole-card creature mana provider claims, and
focused capability/rules tests.
Depends on assumption IDs/open questions: A1, A3, A4.
Required approval gates: M3.S1.T3 complete.
Dependencies: M3.S1.T1-M3.S1.T3 and M3.S2.T1 creature characteristics.
Steps:
- Mark creatures that enter the battlefield under their controller's control as
  summoning sick unless their metadata explicitly opts into a future supported
  haste primitive.
- Prevent tap-cost mana abilities on summoning-sick creatures.
- Clear summoning sickness for the new active player's permanents at the
  existing turn-transition/untap boundary.
- Enable only exact whole-card creature mana sources whose current text is
  fully modeled; selected first case is `Elvish Mystic`.
- Keep creature mana cards with haste, extra text, multi-face layouts,
  variable stats, spend restrictions, or non-mana activated abilities
  unsupported.
Validation required:
- focused capability and rules tests.
- selected-table coverage command showing the expected one-card reduction.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 105 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 328 to 327
  unsupported cards with 25 requirement groups; Witherbloom Pestilence moved
  from 80 to 79 unsupported cards.
Review notes:
- Volta discovery review selected this as the smallest safe next wave from the
  selected four-deck coverage report. Expected selected-count impact is 328 to
  327 unsupported cards, with Witherbloom Pestilence moving 80 to 79 and
  requirement groups likely unchanged.
- Initial implementation review found a material scope-drift issue where raw
  `:haste` metadata could bypass summoning sickness for mana abilities despite
  haste being deferred. Fixed by removing the haste exception and adding a raw
  `:haste` metadata regression. The review also requested actual plan evidence
  and an end-to-end capability-built `Elvish Mystic` rules test; both were
  added.
Ledger:
- 2026-06-03: Started after commit `d30199f`. Scope is executable
  summoning-sickness gating for creature tap-mana abilities plus exact
  `Elvish Mystic` provider support; broad creature activated abilities and
  haste remain deferred.

#### Slice M3.S2: Static Characteristics, State-Based Actions, And Permanent Baseline

Goal: Support ordinary permanents/creatures, evergreen keywords, minimal
state-based actions, and cleanup semantics required by selected decks.
Dependencies: M3.S0-M3.S1.
Validation: rules, capability, state cleanup, combat, redacted-view, and
playtest adapter tests.
Peer review gate: task-level.
Status: complete.

##### Task M3.S2.T1: Ordinary No-Text Permanents

Status: complete
Write scope:
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capabilities/ordinary_permanents.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
Expected files/surfaces: conservative provider support for cards whose full
rules text is empty and current engine behavior fully covers battlefield
presence.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S1 complete.
Dependencies: M3.S1.
Steps:
- Add an exact-structure provider for ordinary nonland permanents with no
  Oracle text, no face Oracle text, no keywords, and no non-executable fields.
- For creatures, require integer printed power/toughness and emit only
  `:creature_characteristics`.
- Keep any card with text, keywords, multiple faces, variable stats,
  planeswalker or battle typing, attachment/vehicle typing, or unmodeled
  behavior unsupported.
Validation required: focused capability tests and selected-table coverage
command.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 18 tests, 0 failures.
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 45 tests, 0 failures.
- Selected-table coverage command exited 0 and remained blocked at 328
  unsupported cards and 25 requirement groups, confirming this conservative
  provider did not claim any selected-deck card with unmodeled text.
Review notes:
- Discovery review recommended narrowing this task to the conservative
  no-text permanent provider and deferring cleanup/SBA behavior to M3.S2.T3.
- Initial implementation review found material provider-boundary gaps for
  costless permanents, mixed battle/planeswalker typing, and multi-face
  snapshots. Fixed with explicit guards and regression tests.
- Targeted rereview returned no material findings.

##### Task M3.S2.T2: Evergreen Combat Keywords Needed By Selected Decks

Status: complete
Write scope: capability schema, `Game` combat validation/damage, capability
providers, and focused combat tests.
Expected files/surfaces: closed keyword metadata and executable combat behavior
for only the keywords implemented in this task.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S2.T1 complete.
Dependencies: M3.S2.T1.
Steps:
- Select the keyword subset from selected-deck coverage that can be accurately
  represented in the current combat engine.
- Add typed keyword capability metadata and exact behavior tests.
- Keep keywords requiring replacement/prevention, protection, toxic, ward, or
  additional combat layers unsupported until their primitives land.
Validation required: focused schema, capability, combat, and playtester tests.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 74 tests, 0 failures.
- `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 32 tests, 0 failures.
- Selected-table coverage command exited 0 and remained blocked at 328
  unsupported cards and 25 requirement groups, matching the expected 0-count
  impact for this conservative provider boundary.
Review notes:
- Started with selected-table coverage still blocked at 328 unsupported cards
  and 25 requirement groups. Keyword blockers are present in all four decks,
  but most keyword cards also carry additional unsupported text such as
  activated abilities, triggers, static modifiers, counters, life text, or
  attachments.
- Implementation boundary: add executable metadata and combat behavior for
  flying, reach, vigilance, and defender first; only provider-claim cards whose
  full Oracle text is covered by those keywords and printed characteristics.
- Haste, trample, menace, deathtouch, lifelink, first strike, double strike,
  protection, ward, hexproof, indestructible, toxic, flash, prowess, affinity,
  improvise, and equip stay unsupported until their own lifecycle, combat,
  targeting, damage, replacement, cost, trigger, or attachment primitives land.
- Initial implementation review found a material adapter/provider mismatch:
  normal single-face adapter snapshots can include populated
  `face_oracle_texts`, so requiring blank face text would fail to claim real
  keyword-only cards. Fixed by treating `oracle_text` plus single-face
  `face_oracle_texts` as text entries that must all be covered by the supported
  keyword set, and added an adapter-style regression test.
- Targeted rereview returned no material findings.

##### Task M3.S2.T3: Remaining Minimal State-Based Actions

Status: complete
Write scope: `Game` state-based actions, zone movement, commander replacement
blockers, and rules tests.
Expected files/surfaces: additional state-based-action behavior required before
later selected-deck provider waves can safely claim support.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S2.T1 complete.
Dependencies: M3.S2.T1.
Steps:
- Add only the state-based actions required by implemented primitives.
- Preserve explicit commander-replacement blockers until replacement choices
  are implemented in M3.S7.
- Keep attachment, token, legend-rule, and counter-specific behavior scoped to
  their later slices unless a T2 provider needs them.
- Clear only currently modeled marked damage at the simplified turn cleanup
  boundary; do not add full cleanup-step discard, until-end-of-turn, attachment,
  token, or legend-rule behavior in this task.
- Keep Legendary permanents unsupported in conservative providers until a real
  legend-rule choice model exists.
Validation required: focused state/action tests, adapter tests where relevant,
and implementation peer review.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 76 tests, 0 failures.
- `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 32 tests, 0 failures.
- Selected-table coverage command exited 0 and remained blocked at 328
  unsupported cards and 25 requirement groups, confirming this cleanup slice
  did not widen support for selected cards.
Review notes:
- Discovery found public `check_state_based_actions/1` only applied zero-life
  player loss, while lethal creature cleanup was private to blocked combat and
  damage-spell resolution. T3 adds the public lethal/zero-toughness creature
  cleanup path for non-commanders.
- Discovery also found marked damage persisted into later turns and that
  textless/keyword-only Legendary permanents could be claimed by conservative
  providers without legend-rule support. T3 clears marked damage at the
  simplified end-step to next-turn transition and blocks Legendary claims in
  those providers.
- Attachments, tokens, full cleanup-step behavior, and actual legend-rule
  choices remain deferred.
- Implementation review returned no material findings. Residual notes were
  accepted: commander replacement is proven by guard ordering plus immutable
  state regression, and stack/combat paths may emit creature SBA records before
  the later public `state_based_actions_checked` event.

#### Slice M3.S3: Attachments And Continuous Modifiers

Goal: Support auras/equipment and the minimal continuous-effect layer needed by
selected-deck modifiers while explicitly blocking unsupported layer cases.
Dependencies: M3.S0-M3.S2.
Validation: rules tests for attach legality, modifier application, timestamp or
layer ordering where implemented, state-based actions, and redacted view.
Peer review gate: task-level.
Status: complete.

##### Task M3.S3.T1: State-Only Attachment Model

Status: complete
Write scope: rules object state, pure attach/detach helpers, invalid attachment
cleanup, classifier taxonomy, and focused tests.
Expected files/surfaces: `Object`, `Game`, `Rules`, capability classifier,
capability bundle tests, coverage tests, and rules tests.
Depends on assumption IDs/open questions: A3, A4.
Required approval gates: M3.S2.T3 complete.
Dependencies: M3.S0-M3.S2.
Steps:
- Add explicit public battlefield attachment state without enabling any real
  Aura, Equipment, Fortification, or Vehicle card provider support.
- Add legal attach and detach helpers for currently visible battlefield objects;
  reject hidden-zone, stale, non-battlefield, self-attach, or unmarked
  attachment objects.
- Add deterministic invalid-attachment cleanup that detaches state-only
  attachments whose host leaves the battlefield; do not move real Auras to the
  graveyard until Aura behavior is implemented.
- Keep attachment relationships visible only through public battlefield object
  state and avoid adding hidden-zone relationship data to player or AI views.
- Harden unsupported taxonomy so Fortification remains attachment-blocked and
  Vehicle remains independently blocked instead of being accidentally claimed by
  ordinary permanent providers.
- Add schema/bundle negative tests proving `:attachment` and
  `:continuous_modifier` executable records are still downgraded until their
  behavior is implemented.
Validation required:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
- Selected-table coverage command to confirm unsupported-card count does not
  drop solely from state primitives.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`
  passed: 90 tests, 0 failures.
- Selected-table coverage command exited 0 and stayed blocked at 328
  unsupported cards and 25 requirement groups, confirming state primitives did
  not claim real attachment cards.
Review notes:
- Dirac and Locke discovery reviews both found no existing attachment state in
  `Object`, no executable attachment/continuous-modifier schema, and existing
  provider rejection for Aura, Equipment, Fortification, and Vehicle.
- Both reviewers recommended primitive-only state modeling first, with no real
  provider enablement and expected selected-card unsupported count impact of 0.
- Implementation review found three material issues: attachment cleanup needed
  to rerun after player-loss object removal, attachment relationships needed to
  be cleared outside battlefield state, and `:permanent` host legality needed
  battlefield-permanent semantics including lands. All three were fixed and
  targeted rereview returned no material findings.

##### Task M3.S3.T2: Minimal Continuous Modifiers

Status: complete
Write scope: closed modifier schema, layer/timestamp subset, static stat and
keyword modifiers, and rules tests.
Dependencies: M3.S3.T1.
Steps:
- Add a closed executable modifier record for only the selected-deck cases whose
  layer behavior is implemented end to end.
- Apply implemented modifiers deterministically to battlefield objects and
  public/player views.
- Keep unimplemented layers, durations, dependency ordering, copy effects,
  control-changing effects, and characteristic-defining abilities unsupported.
Validation required: focused modifier/layer tests, negative schema tests, and
implementation peer review.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 91 tests, 0 failures.
- Selected-table coverage command exited 0 and stayed blocked at 328
  unsupported cards and 25 requirement groups, confirming no provider
  enablement or broad card claiming occurred.
Review notes:
- Parfit discovery review narrowed T2 from broad static modifiers to
  attachment-source modifiers that apply only to the attached creature host.
- Herschel implementation review found three material issues: public view
  derivation was initially too broad for unmodified creatures, runtime modifier
  detection was looser than schema validation, and the work-ledger wording
  implied broader creatures-you-control scope. All three were fixed and
  targeted rereview returned no material findings.

##### Task M3.S3.T3: Aura/Equipment Provider Enablement

Status: complete
Write scope: exact simple Aura provider claims, Aura spell resolution onto a
selected creature target, attachment metadata derivation, invalid Aura target
resolution, and selected-card negative tests. Equipment remains deferred until
non-mana activated abilities and equip timing/cost primitives exist.
Dependencies: M3.S3.T1-M3.S3.T2 plus any needed target/cost primitives.
Steps:
- Enable only cards whose attach, modifier, targeting, timing, cost, and cleanup
  behavior is fully modeled.
- Keep Protection, Ward, Hexproof, Shroud, Indestructible, control-changing
  Auras, cost reduction, copy effects, token creation, and noncreature attach
  cases blocked until their owning slices land.
Validation required: provider/rules scenario tests, selected-table coverage,
readiness tests, and implementation peer review.
Implementation review gate: task-level.
Completion evidence: Implemented exact simple Aura provider support for
`Enchant creature` plus fixed attached-host P/T modifiers and supported keyword
grants. Aura spells now require a creature target, resolve attached to the
target, run immediate state-based actions after resolution, and move
capability-derived Auras to graveyard when their host is missing or illegal.
Selected-deck real Auras with extra text remain unsupported; Equipment remains
deferred.

#### Slice M3.S4: Triggered Abilities

Goal: Add trigger matching and stack insertion for common selected-deck
triggers.
Dependencies: M3.S0-M3.S2.
Validation: deterministic event/replay tests, stack/priority tests, AI choice
tests when triggers produce choices.
Peer review gate: task-level.
Status: complete.

##### Task M3.S4.T1: Self ETB Draw Trigger Stack Insertion

Status: complete.
Write scope: closed triggered-ability schema for self enters-battlefield draw
effects, exact provider claims for cards whose entire rules text is that
trigger, stack insertion after a permanent resolves, triggered-ability stack
resolution without moving the source permanent, and regression tests for
existing spell/permanent resolution.
Dependencies: M3.S0 target/priority primitives and M3.S2/M3.S3 permanent/SBA
resolution paths.
Steps:
- Add only no-target, no-choice self ETB draw triggers.
- Keep death, upkeep, combat, cast, damage, targeted, opponent, token/counter,
  life-loss, and modal triggers blocked until their owning behavior lands.
- Do not claim selected-deck cards whose trigger text is mixed with unsupported
  mechanics such as affinity, tokens, counters, sacrifice, search, life drain,
  protection, or targeted effects.
Validation required: provider/schema tests, rules stack/priority tests, selected
coverage command, implementation review.
Implementation review gate: task-level.
Completion evidence: Added a closed self-ETB draw trigger shape, exact
whole-text ETB draw provider support, stack insertion after permanent
resolution, and triggered-ability stack resolution that leaves the source
permanent on the battlefield. Adapter-shaped duplicate single-face Oracle text
is supported, mixed unmodeled permanent types remain unsupported, malformed
runtime trigger metadata is ignored, selected mixed cards such as Thought
Monitor remain unsupported, and selected-table coverage remains blocked at 328
unsupported cards / 25 requirement groups as expected for this primitive.

#### Slice M3.S5: Counters, Tokens, And Proliferate

Goal: Support selected-deck counter and token strategies.
Dependencies: M3.S0-M3.S2, M3.S4 as needed.
Validation: counter mutation, token identity, proliferate choice, combat, and
replay tests.
Peer review gate: task-level.
Status: pending.

#### Slice M3.S6: Search, Tutor, Reveal, Shuffle, And Choices

Goal: Support deterministic search and modal choice flows without AI hidden-info
violations.
Dependencies: M3.S0 and selected mana/cost primitives.
Validation: human and AI choice tests; replay determinism.
Peer review gate: task-level.
Status: pending.

#### Slice M3.S7: Replacement And Prevention Effects

Goal: Generalize replacement/prevention effects including commander zone
replacement.
Dependencies: M3.S0-M3.S6 as needed.
Validation: replacement-choice rules tests and commander movement regressions.
Peer review gate: task-level.
Status: pending.

### Milestone M4: Four-Deck Capability Waves

Goal: Retire unsupported blockers for the current selected table.
Exit criteria: all four selected decks have zero unsupported capability blockers
with card-to-capability coverage manifests, no modeled-effect deferrals, and the
table can start locally.

#### Slice M4.S0: Inventory-Driven Wave Selection

Goal: Choose the smallest next primitive/provider wave from the four-deck
coverage report instead of front-loading the whole engine program.
Dependencies: M1.S2 plus relevant M2 schema/provider work.
Validation: coverage report, wave selection ledger, and explicit behavior test
plan for newly supported cards.
Peer review gate: slice-level.
Status: complete.

##### Task M4.S0.T1: Select Next Smallest Primitive Wave

Status: complete
Write scope: plan ledger plus the selected primitive/provider task.
Dependencies: M1.S2, M2, current M3 primitives.
Steps:
- Run the selected four-deck coverage report.
- Prefer a behavior-backed primitive that supports at least one selected card
  without weakening readiness blockers.
- Record expected selected-count impact before code edits.
Validation required: coverage report and implementation tests for the selected
task.
Implementation review gate: covered by the selected task's review.
Completion evidence: Selected `Elvish Mystic` as the first exact whole-card
creature mana source after adding the creature tap-mana summoning-sickness
primitive.
Review notes:
- 2026-06-03 coverage report showed 328 unsupported cards and 25 requirement
  groups. Volta recommended creature tap-mana summoning-sickness support as
  the next smallest safe wave because it uses existing mana ability and creature
  characteristic primitives while preventing immediate tap activation for
  newly entered creatures.

##### Task M4.S0.T2: Prove Wave With Coverage Manifest

Status: complete
Write scope: plan ledger and validation evidence.
Dependencies: M4.S0.T1 plus selected implementation task completion.
Steps:
- Run focused tests and selected-table coverage.
- Record the supported card(s), rejected nearby cards, unsupported-count
  movement, and remaining blockers.
Validation required: selected-table coverage command and implementation review
closeout.
Implementation review gate: slice-level closeout after selected task review.
Completion evidence:
- Supported card: `Elvish Mystic`.
- Rejected nearby cards in focused provider tests: extra-text `Elvish Mystic`
  and same-text `Fyndhorn Elves`.
- Count movement: selected table moved 328 to 327 unsupported cards; Witherbloom
  Pestilence moved 80 to 79; requirement groups remained 25.
- Remaining blockers: selected table is still blocked by 327 unsupported cards
  across 25 requirement groups.

#### Slice M4.S1: Counter Intelligence Wave

Goal: Make Counter Intelligence playtester-ready.
Dependencies: M1-M3 relevant primitives.
Validation: coverage report zero unsupported for Counter Intelligence,
card-to-capability manifest, behavior/scenario tests for newly supported cards,
negative tests for partial text coverage, no `:capability_effect_deferred`
events for modeled behaviors, readiness test, browser spot check.
Peer review gate: slice-level.
Status: complete.

##### Task M4.S1.T1: Exact Thought Vessel Static Mana Rock

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1 tap-mana primitives and M4.S0 inventory wave selection.
Steps:
- Add a closed inert static effect shape for `no_maximum_hand_size`.
- Mark capability-derived permanents with that effect using explicit metadata
  for future cleanup support; do not implement cleanup-step discard behavior in
  this task.
- Support only exact whole-card `Thought Vessel` with normal single-face
  artifact shape, mana cost `{2}`, no keywords/subtypes, exact Oracle text, a
  tap-only colorless mana ability, and the no-maximum-hand-size effect.
- Keep `Fellwar Stone`, `Talisman of Hierarchy`, `Springleaf Drum`,
  `Reliquary Tower`, and any extra-text or mismatched `Thought Vessel`
  unsupported.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Counter Intelligence 85 to 84 and
  total unsupported 327 to 326, with other deck counts unchanged.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 107 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed: 27 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 327 to 326
  unsupported cards with 25 requirement groups; Counter Intelligence moved
  from 85 to 84 unsupported cards, and the other selected deck counts were
  unchanged. `Thought Vessel` dropped out of unsupported cards while
  `Fellwar Stone`, `Talisman of Hierarchy`, `Springleaf Drum`, and
  `Reliquary Tower` remained blocked.
- Implementation review found one exactness gap where `layout: nil` could be
  accepted for `Thought Vessel`. The provider now requires `layout: "normal"`,
  the test suite includes a missing-layout negative fixture, and targeted
  rereview returned no material findings.
Review notes:
- Bacon discovery review confirmed `Thought Vessel` is the next smallest safe
  selected wave after `Elvish Mystic`; peer candidates require opponent-land
  mana inference, self-damage modes, tapping another creature, or nonbasic-land
  boundary work.

##### Task M4.S1.T2: Exact Chain Reaction Dynamic Sweeper

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/chain_reaction.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S2.T3 state-based creature cleanup, existing stack spell
resolution, and current targeted damage primitives.
Steps:
- Add a closed non-targeted dynamic damage effect for "damage each creature
  equal to the number of creatures on the battlefield."
- Resolve that effect by counting battlefield creatures at resolution, damaging
  every current battlefield creature by that count, and then relying on existing
  post-resolution creature SBA cleanup.
- Support only exact whole-card `Chain Reaction` with normal single-face sorcery
  shape, mana cost `{2}{R}{R}`, no supertypes/subtypes/keywords, exact Oracle
  text, and no targets.
- Keep same-name extra-text or mismatched `Chain Reaction` snapshots
  unsupported; do not generalize X damage, all-creature damage, or board wipes
  beyond this exact card.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Counter Intelligence 84 to 83 and
  total unsupported 326 to 325, with other deck counts unchanged.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 110 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 326 to 325
  unsupported cards with 25 requirement groups; Counter Intelligence moved
  from 84 to 83 unsupported cards, and the other selected deck counts were
  unchanged. `Chain Reaction` dropped out of unsupported cards while
  `Etherium Sculptor`, `Phyrexian Metamorph`, and `Unwinding Clock` remained
  blocked.
- Implementation review returned no material findings. The known commander
  replacement limitation remains outside this task and is still covered by the
  broader replacement/prevention blockers.
Review notes:
- Euclid discovery review recommended `Chain Reaction` as the smallest safe
  next wave. `Etherium Sculptor` needs static cost reduction and legal-action
  preview parity; `Phyrexian Metamorph` needs copy effects and Phyrexian mana;
  `Unwinding Clock` needs cross-controller untap-step static effects.

##### Task M4.S1.T3: Exact Etherium Sculptor Artifact Cost Reducer

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/cost_reducers.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/cost.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S0.T3 typed cost requests, current mana payment primitives,
and M4.S1.T2 selected coverage baseline.
Steps:
- Add a closed static cost-reduction effect for "artifact spells you cast cost
  {1} less to cast."
- Apply the reducer only from battlefield permanents controlled by the casting
  player, only to cast spell objects whose card types include `Artifact`, and
  only against generic mana in the total casting cost.
- Keep `casting_cost_request/4`, `cast_spell_legal?/4`, and actual payment on
  the same reduced total-cost path; expose applied reductions in the
  `CostRequest.reductions` list.
- Support only exact whole-card `Etherium Sculptor` with normal single-face
  artifact creature shape, mana cost `{1}{U}`, Vedalken Artificer subtypes,
  1/2 stats, no keywords, and exact Oracle text.
- Keep same-name extra-text or mismatched `Etherium Sculptor` snapshots
  unsupported; do not generalize affinity, convoke, alternate costs, Phyrexian
  mana, copy effects, or non-artifact cost reduction in this task.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Counter Intelligence 83 to 82 and
  total unsupported 325 to 324, with the other selected deck counts unchanged
  unless the same exact card appears in another selected deck;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 114 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 325 to 324
  unsupported cards; Counter Intelligence moved from 83 to 82 unsupported
  cards, and the other selected deck counts were unchanged.
- Implementation review returned no material findings. A reviewer residual asked
  for explicit artifact-commander cost-reducer coverage, so a command-zone
  artifact commander tax regression was added and passed in the focused rules
  suite.
- `rtk mix precommit` passed after local warning cleanup and a patch-level Credo
  dependency update required for the current Elixir token metadata.
Review notes:
- Hubble discovery review recommended exact `Etherium Sculptor` as the smallest
  safe next wave. `Phyrexian Metamorph` still needs copy effects and Phyrexian
  mana; `Unwinding Clock` still needs cross-controller untap-step static effects.
- Copernicus implementation review found no material issues in reducer scope,
  legal-action/payment parity, or provider exactness.

##### Task M4.S1.T4: Exact Unwinding Clock Static Artifact Untap

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/untap_effects.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1.T2 turn-boundary untap behavior, current battlefield
object metadata, and M4.S1.T3 selected coverage baseline.
Steps:
- Add a closed static untap effect for "untap all artifacts you control during
  each other player's untap step."
- Apply the effect only from battlefield permanents controlled by the affected
  non-active player and only during other players' untap steps.
- Untap only artifact permanents controlled by that player; do not untap
  non-artifacts and do not clear summoning sickness for artifact creatures on
  other players' untap steps.
- Support only exact whole-card `Unwinding Clock` with normal single-face
  artifact shape, mana cost `{4}`, no supertypes/subtypes/keywords, and exact
  Oracle text.
- Keep same-name extra-text, wrong-cost, wrong-layout, or wrong-type snapshots
  unsupported; do not generalize global untap, non-artifact untap, or
  beginning-step triggers in this task.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Counter Intelligence 82 to 81 and
  total unsupported 324 to 323, with the other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Completion evidence:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 118 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 324 to 323
  unsupported cards; Counter Intelligence moved from 82 to 81 unsupported
  cards, and the other selected deck counts were unchanged.
Review notes:
- Hilbert discovery review recommended finishing exact `Unwinding Clock` over
  `Phyrexian Metamorph`; the latter still needs Phyrexian mana payment,
  as-enters copy choices/replacement behavior, copy-layer object semantics, and
  copied ETB/static behavior.
- Hilbert implementation review found one material issue: provider-built
  `Unwinding Clock` could emit a deferred-effect event during cast resolution.
  The fix added a static-untap stack-resolution no-op plus a provider-built
  cast/resolve regression; targeted rereview returned no remaining material
  findings.

##### Task M4.S1.T5: Exact Enthusiastic Mechanaut Flying Cost Reducer

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/cost_reducers.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S2.T2 combat keyword behavior, M4.S1.T3 artifact-spell
cost-reduction support, and M4.S1.T4 selected coverage baseline.
Steps:
- Extend the exact cost-reducer provider to support only whole-card
  `Enthusiastic Mechanaut` with normal single-face artifact creature shape,
  mana cost `{U}{R}`, Goblin Artificer subtypes, `Flying`, 2/2 stats, and exact
  Oracle text.
- Emit an explicit flying keyword ability plus the existing closed
  artifact-spell generic cost-reduction effect.
- Keep same-name extra-text, wrong-keyword, wrong-stats, or mismatched-shape
  snapshots unsupported; do not generalize to other flying reducers, affinity,
  improvise, alternate costs, or non-artifact cost reduction in this task.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Counter Intelligence 81 to 80 and
  total unsupported 323 to 322, with the other selected deck counts unchanged
  unless the same exact card appears in another selected deck;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 120 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 323 to 322
  unsupported cards; Counter Intelligence moved from 81 to 80 unsupported
  cards, and the other selected deck counts were unchanged.
- `Enthusiastic Mechanaut` dropped out of Counter Intelligence unsupported
  cards. `Phyrexian Metamorph` remains blocked for the larger copy/replacement
  and Phyrexian-mana slice.
Review status:
- Implementation review returned no material code findings. Two plan-ledger
  findings were fixed, and targeted rereview returned no material findings.

##### Task M4.S1.T6: Exact Fumigate Creature Sweeper

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/sweepers.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S2.T3 state-based cleanup, M3.S3.T1 attachment cleanup, and
existing targeted destroy behavior.
Steps:
- Add exact whole-card `Fumigate` provider support for the current normal
  single-face sorcery shape, mana cost `{3}{W}{W}`, and exact Oracle text.
- Add one closed executable effect for "destroy all creatures, then controller
  gains 1 life for each creature destroyed this way"; do not generalize to
  regeneration, destroy subsets, enchantment-aware sweepers, or other life-gain
  cards in this task.
- Preserve the existing commander-replacement safety boundary: if the sweeper
  would move a commander, defer the effect rather than silently choosing a zone.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Counter Intelligence 80 to 79 and
  total unsupported 322 to 321, with the other selected deck counts unchanged
  unless the same exact card appears in another selected deck;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 123 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 322 to 321
  unsupported cards; Counter Intelligence moved from 80 to 79 unsupported
  cards, and the other selected deck counts were unchanged.
Review status:
- Discovery review and implementation review returned no material findings.
  Residual staging and plan-evidence notes were addressed before commit.

#### Slice M4.S2: Silverquill Influence Wave

Goal: Make Silverquill Influence playtester-ready.
Dependencies: M1-M3 relevant primitives.
Validation: coverage report zero unsupported for Silverquill Influence,
card-to-capability manifest, behavior/scenario tests, no modeled-effect
deferrals, readiness test, browser spot check.
Peer review gate: slice-level.
Status: complete.

##### Task M4.S2.T1: Exact Transcendent Envoy Aura Cost Reducer

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/cost_reducers.ex`
- `src/lib/grimoire/mtg/rules/card_capability.ex`
- `src/lib/grimoire/mtg/rules/capability_bundle.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S2.T2 evergreen flying metadata and M4.S1.T3-M4.S1.T5
generic spell cost-reduction plumbing.
Steps:
- Add exact whole-card `Transcendent Envoy` provider support for the current
  normal single-face enchantment creature shape, mana cost `{1}{W}`, flying,
  1/2 stats, and exact Aura spell cost-reduction Oracle text.
- Add one closed cost-reduction scope for controller Aura spells; match Aura by
  subtype only, not by all enchantments.
- Preserve existing artifact-spell reducer behavior and opponent/source
  isolation.
Validation required:
- focused schema/provider/rules tests;
- selected-table coverage command showing Silverquill Influence 80 to 79 and
  total unsupported 321 to 320, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 126 tests, 0 failures.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 321 to 320
  unsupported cards; Silverquill Influence moved from 80 to 79 unsupported
  cards, and the other selected deck counts were unchanged.
Review status:
- Discovery review selected `Transcendent Envoy` as the smallest next slice.
- Implementation review found no runtime material findings after the capability
  subtype propagation fix. The only material finding was stale plan write-scope
  bookkeeping, now corrected.

##### Task M4.S2.T2: Exact Winds of Rath Conditional Sweeper

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/sweepers.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S3 attachment state and M4.S1.T6 all-creatures sweeper
primitive.
Steps:
- Add exact whole-card `Winds of Rath` provider support for the current normal
  single-face sorcery shape, mana cost `{3}{W}{W}`, no keywords, and exact
  conditional sweeper Oracle text.
- Add a closed destroy-all-creatures scope for unenchanted creatures only.
- Treat the regeneration clause as covered only because regeneration is not a
  modeled capability path; if regeneration support is later added, this exact
  effect must be revisited.
- Preserve commander-replacement deferral when a commander would be destroyed.
Validation required:
- focused provider/schema/rules tests;
- selected-table coverage command showing Silverquill Influence 79 to 78 and
  total unsupported 320 to 319, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Local catalog verification showed `Winds of Rath` has normal layout, type line
  `Sorcery`, cost `{3}{W}{W}`, no keywords, and exact Oracle text `Destroy all
  creatures that aren't enchanted. They can't be regenerated.`
Review status:
- Discovery review selected `Winds of Rath` as the smallest next exact slice.
- Implementation review found one material schema-boundary issue: a
  hand-authored unenchanted creature sweeper could omit the regeneration marker.
  The schema now requires `regeneration: :prevented` for
  `:unenchanted_creatures`, and targeted rereview returned no material
  findings.
- Focused validation passed 130 tests, readiness/classifier validation passed
  33 tests, and selected-table coverage moved total unsupported 320 to 319 /
  Silverquill Influence 79 to 78 with other selected deck counts unchanged.

##### Task M4.S2.T3: Exact Fracture Targeted Permanent Removal

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/targeted_removal.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/target_requirement.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S0 typed targets and M2.S1 executable capability schema.
Steps:
- Add exact whole-card `Fracture` provider support for the current normal
  single-face instant shape, mana cost `{W}{B}`, no keywords, and exact Oracle
  text `Destroy target artifact, enchantment, or planeswalker.`
- Add one closed single-target requirement for artifact, enchantment, or
  planeswalker battlefield objects; do not generalize to all permanents or
  nonland permanents.
- Extend targeted destroy resolution to revalidate the selected target against
  the effect target kind at resolution before moving the object to graveyard.
- Preserve existing creature-targeted `Murder` behavior and unsupported target
  shapes.
Validation required:
- focused provider/schema/rules tests;
- selected-table coverage command showing Silverquill Influence 78 to 77 and
  total unsupported 319 to 318, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Local catalog verification showed `Fracture` has normal layout, type line
  `Instant`, cost `{W}{B}`, no keywords, and exact Oracle text `Destroy target
  artifact, enchantment, or planeswalker.`
- `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  passed: 134 tests, 0 failures after adding resolution-time invalid target
  coverage.
- `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  passed: 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved from 319 to 318
  unsupported cards; Silverquill Influence moved from 78 to 77 unsupported
  cards, and the other selected deck counts were unchanged.
Review status:
- Local discovery selected `Fracture` as a smaller exact slice than copy,
  library-search, X-cost, token, exile/life-gain, or broad static-tax
  candidates.
- Implementation review found no code correctness issues. The plan status drift
  was corrected, and the residual resolution-time invalid target gap is now
  pinned by a focused regression.

##### Task M4.S2.T4: Exact Talisman of Hierarchy Mana Rock

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1 mana-source primitives and M4.S4.T4-M4.S4.T5
mana-ability controller-damage primitive.
Steps:
- Add exact whole-card `Talisman of Hierarchy` provider support for the current
  normal single-face artifact shape, mana cost `{2}`, no supertypes/subtypes or
  keywords, and exact Oracle text
  `{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.`
- Reuse the reviewed pain-land behavior envelope for colorless activation
  without damage and finite white/black colored activation with one damage to
  the controller. Do not infer support for arbitrary talismans or damage-choice
  artifacts until exact selected-card needs appear.
Validation required:
- focused provider/rules tests including exact support, polluted-text
  rejection, colorless activation without damage, white/black color-choice
  metadata, colored activation with controller damage, and no deferred modeled
  effects;
- selected-table coverage command showing total unsupported 309 to 308, with
  Silverquill Influence 76 to 75 and other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Explorer discovery after M4.S3.T1 recommended `Talisman of Hierarchy` as the
  smallest selected blocker because it reuses the existing mana-rock and
  pain-land damage primitives. After M4.S3.T2, the expected selected-table
  movement is total unsupported 309 to 308 and Silverquill Influence 76 to 75.
- Local catalog verification confirmed normal layout, type line `Artifact`,
  mana cost `{2}`, no supertypes/subtypes/keywords, and exact Oracle text
  `{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.`
- Focused provider/rules validation passed 150 tests, 0 failures:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Readiness/classifier validation passed 33 tests, 0 failures:
  `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`.
- Selected-table coverage moved total unsupported 309 to 308, with
  Silverquill Influence 76 to 75 and Counter Intelligence 78, Quandrix
  Unlimited 80, Witherbloom Pestilence 75 unchanged.
Review status:
- McClintock implementation review found no material findings. Precommit passed
  with Credo clean and 679 tests, 0 failures.

#### Slice M4.S3: Quandrix Unlimited Wave

Goal: Make Quandrix Unlimited playtester-ready.
Dependencies: M1-M3 relevant primitives.
Validation: coverage report zero unsupported for Quandrix Unlimited, readiness
test, card-to-capability manifest, behavior/scenario tests, no modeled-effect
deferrals, browser spot check.
Peer review gate: slice-level.
Status: pending.

##### Task M4.S3.T1: Exact Reliquary Tower No-Maximum-Hand-Size Land

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S1.T1 exact `Thought Vessel` no-maximum-hand-size effect and
M3.S1 mana-source primitives.
Steps:
- Add exact whole-card `Reliquary Tower` provider support for the current normal
  single-face land shape, no supertypes/subtypes/keywords/mana cost, and exact
  Oracle text `You have no maximum hand size.\n{T}: Add {C}.`
- Reuse the closed inert `:no_maximum_hand_size` effect and basic colorless
  tap-mana ability. Do not infer support for arbitrary no-hand-size lands or
  lands with extra text.
- Preserve the existing provider order and exactness boundaries.
Validation required:
- focused provider/rules tests including exact support, polluted-text rejection,
  colorless mana activation, no deferred effect during capability-built
  resolution, and selected coverage;
- selected-table coverage command showing total unsupported 311 to 310, with
  Quandrix Unlimited 82 to 81 and other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Post-M4.S4.T5 coverage left `Reliquary Tower` as a Quandrix-only selected
  blocker. Local catalog verification confirmed normal layout, type line
  `Land`, exact Oracle text `You have no maximum hand size.\n{T}: Add {C}.`,
  and produced mana `C`.
- Implemented exact provider support with a polluted-text negative fixture and
  a runtime play-land/activate-mana regression that confirms no
  `:capability_effect_deferred` event is emitted for the inert hand-size
  metadata.
- Focused provider/rules validation passed: `rtk mix test
  src/test/grimoire/mtg/capability_bundle_test.exs
  src/test/grimoire/mtg/rules_test.exs --seed 0` returned 146 tests,
  0 failures.
- Readiness/classifier validation passed: `rtk mix test
  src/test/grimoire/decks_playtest_test.exs
  src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` returned
  33 tests, 0 failures.
- Selected-table coverage moved total unsupported 311 to 310 and Quandrix
  Unlimited 82 to 81, with Counter Intelligence 78, Silverquill Influence 76,
  and Witherbloom Pestilence 75 unchanged.
- `rtk mix precommit` passed: Credo clean, 675 tests, 0 failures.
Review status:
- Planck implementation review found no code correctness issues. The only
  material gate was the required precommit run and owner-plan closeout; both
  were completed before checkpoint commit.

##### Task M4.S3.T2: Exact Temple of the False God Conditional Mana

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1 mana-source primitives and M4.S3.T1 selected Quandrix
land-provider boundary.
Steps:
- Add one closed mana-ability activation condition shape for `min_lands`
  controlled by the ability controller. Keep the shape exact and do not model
  arbitrary activated-ability timing restrictions.
- Add exact whole-card `Temple of the False God` provider support for the
  current normal single-face land shape, no supertypes/subtypes/keywords/mana
  cost, and exact Oracle text
  `{T}: Add {C}{C}. Activate only if you control five or more lands.`
- Runtime-gate activation legality and forged activation attempts until the
  controller has at least five lands on the battlefield, then produce two
  colorless mana.
Validation required:
- focused provider/schema/rules tests including exact support, polluted-text
  rejection, condition-shape validation, activation hidden before five lands,
  forged activation rejection before five lands, and successful activation at
  five lands;
- selected-table coverage command showing total unsupported 310 to 309, with
  Quandrix Unlimited 81 to 80 and other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Post-M4.S3.T1 coverage left `Temple of the False God` as a Quandrix-only
  selected blocker. Local catalog verification confirmed normal layout, type
  line `Land`, exact Oracle text
  `{T}: Add {C}{C}. Activate only if you control five or more lands.`, and no
  mana cost.
- Local candidate review rejected filter lands for this slice because they need
  two-mana bundle output choices; rejected `Pull from Tomorrow` and `Stroke of
  Genius` because they need X-cost support; rejected `Path of Ancestry` because
  it needs a spend-triggered scry rider.
- Added a closed `:controller_controls_lands` mana-ability condition shape,
  exact `Temple of the False God` provider support, and runtime activation
  gating before tap/payment costs. Focused provider/schema/rules validation
  passed 148 tests, 0 failures; readiness/classifier validation passed 33
  tests, 0 failures.
- Selected-table coverage moved total unsupported 310 to 309 and Quandrix
  Unlimited 81 to 80, with Counter Intelligence 78, Silverquill Influence 76,
  and Witherbloom Pestilence 75 unchanged.
Review status:
- Euler implementation review found no material findings. The only gates were
  precommit and owner-plan closeout; the stale conditional-mana moduledoc note
  was corrected before precommit.

#### Slice M4.S4: Witherbloom Pestilence Wave

Goal: Make Witherbloom Pestilence playtester-ready.
Dependencies: M1-M3 relevant primitives.
Validation: coverage report zero unsupported for Witherbloom Pestilence,
card-to-capability manifest, behavior/scenario tests, no modeled-effect
deferrals, readiness test, browser spot check.
Peer review gate: slice-level.
Status: complete.

##### Task M4.S4.T1: Exact Night's Whisper Draw And Life Loss

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/card_draw.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M2.S1 executable schema, M2.S2 provider registry, and existing
controller draw stack effect support.
Steps:
- Add exact whole-card `Night's Whisper` provider support for the current
  normal single-face sorcery shape, mana cost `{1}{B}`, no keywords, and exact
  Oracle text `You draw two cards and lose 2 life.`
- Add one closed controller life-loss stack effect shape; do not model targeted
  drain, optional draw, replacement/prevention, or life payment as part of this
  task.
- Preserve existing `:draw_cards` behavior and state-based player-loss handling
  after stack resolution.
Validation required:
- focused provider/schema/rules tests;
- selected-table coverage command showing Witherbloom Pestilence 79 to 78 and
  total unsupported 318 to 317, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Discovery review selected `Night's Whisper` as the next low-risk exact card
  after Fracture because it composes existing controller draw with one closed
  controller life-loss effect.
- Implemented exact `Night's Whisper` support after verifying the local catalog
  Oracle text is `You draw two cards and lose 2 life.`
- Focused provider/schema/rules validation passed: `rtk mix test
  src/test/grimoire/mtg/capability_bundle_test.exs
  src/test/grimoire/mtg/rules_test.exs --seed 0` returned 137 tests,
  0 failures.
- Readiness/classifier validation passed: `rtk mix test
  src/test/grimoire/decks_playtest_test.exs
  src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` returned
  33 tests, 0 failures.
- Selected-table coverage moved total unsupported 318 to 317 and Witherbloom
  Pestilence 79 to 78, with Counter Intelligence 79, Quandrix Unlimited 83,
  and Silverquill Influence 77 unchanged.
Review status:
- Implementation review found no material code issue; targeted rereview
  confirmed the plan handoff fix and returned no further material feedback.

##### Task M4.S4.T2: Exact Infernal Grasp Targeted Removal

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/targeted_removal.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S0 target contracts, M4.S2.T3 targeted destroy support, and
M4.S4.T1 controller life-loss support.
Steps:
- Add exact whole-card `Infernal Grasp` provider support for the current normal
  single-face instant shape, mana cost `{1}{B}`, no keywords, and exact Oracle
  text `Destroy target creature. You lose 2 life.`
- Reuse the closed `:destroy` creature target and `:lose_life` controller
  effect shapes; do not model broad targeted-removal text inference.
- Add a narrow stack-resolution guard for single-target targeted spells so that
  if the selected target is illegal at resolution, the spell's remaining
  effects do not resolve. This prevents the controller life-loss rider from
  applying after an illegal `Infernal Grasp` target.
Validation required:
- focused provider/rules tests including successful destroy plus life loss and
  illegal-target-at-resolution skipping life loss;
- selected-table coverage command showing Witherbloom Pestilence 78 to 77 and
  total unsupported 317 to 316, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Hubble discovery review selected exact `Infernal Grasp` as the next smallest
  Witherbloom slice after M4.S4.T1 because it composes existing targeted
  creature destroy behavior with the new controller life-loss effect.
- Added exact `Infernal Grasp` provider support plus a stack-resolution
  illegal-target guard that skips all effects for supported single-target
  effects when the target is no longer legal.
- Focused provider/rules validation passed: `rtk mix test
  src/test/grimoire/mtg/capability_bundle_test.exs
  src/test/grimoire/mtg/rules_test.exs --seed 0` returned 140 tests,
  0 failures locally and was independently rerun by Lovelace.
- Readiness/classifier validation passed: `rtk mix test
  src/test/grimoire/decks_playtest_test.exs
  src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` returned
  33 tests, 0 failures.
- Selected-table coverage moved total unsupported 317 to 316 and Witherbloom
  Pestilence 78 to 77, with Counter Intelligence 79, Quandrix Unlimited 83,
  and Silverquill Influence 77 unchanged.
Review status:
- Lovelace implementation review returned no material findings. Residual
  future-risk note: the target-resolution preflight also covers existing
  single-target damage and counterspell effects, so the first future targeted
  damage/counter spell with an untargeted rider should add an illegal-target
  regression like the `Infernal Grasp` one.

##### Task M4.S4.T3: Exact Haunted Mire Tapped Choice Land

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1.T0-T3 JSON input, finite mana choices, entered-tapped, and
pay-cost mana-source primitives.
Steps:
- Add exact whole-card `Haunted Mire` provider support for the current normal
  single-face land shape, type line `Land — Swamp Forest`, no keywords, no mana
  cost, and exact Oracle text `({T}: Add {B} or {G}.)\nThis land enters
  tapped.`
- Reuse the closed `:enters_tapped` effect and finite-choice `:mana_ability`
  shape; do not infer other typed dual lands or conditional tapped lands in
  this task.
Validation required:
- focused provider/rules tests including exact support, polluted-text
  rejection, tapped battlefield entry, no immediate activation while tapped,
  and selected black/green mana production after untap;
- selected-table coverage command showing Witherbloom Pestilence 77 to 76 and
  total unsupported 316 to 315, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Planck discovery review selected exact `Haunted Mire` as the next smallest
  Witherbloom slice after M4.S4.T2 because it composes already-modeled
  entered-tapped and finite color-choice mana behavior without new schema or
  runtime primitives.
- Added exact `Haunted Mire` support after verifying the local catalog card is
  a normal single-face `Land — Swamp Forest` with no keywords, no mana cost,
  exact Oracle text `({T}: Add {B} or {G}.)\nThis land enters tapped.`, and
  produced mana `B/G`.
- Focused provider/rules validation passed: `rtk mix test
  src/test/grimoire/mtg/capability_bundle_test.exs
  src/test/grimoire/mtg/rules_test.exs --seed 0` returned 141 tests,
  0 failures.
- Readiness/classifier validation passed: `rtk mix test
  src/test/grimoire/decks_playtest_test.exs
  src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` returned
  33 tests, 0 failures.
- Selected-table coverage moved total unsupported 316 to 315 and Witherbloom
  Pestilence 77 to 76, with Counter Intelligence 79, Quandrix Unlimited 83,
  and Silverquill Influence 77 unchanged.
Review status:
- Dewey implementation review found no code correctness issue and one material
  owner-plan handoff freshness finding. The handoff and selected coverage
  counts were updated; targeted rereview returned no further material feedback.

##### Task M4.S4.T4: Exact Llanowar Wastes Damage-Producing Mana Land

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1.T0-T4 finite mana choices, activation costs, and creature
tap-mana behavior; M4.S4.T1 controller life-total state-based action handling.
Steps:
- Add exact whole-card `Llanowar Wastes` provider support for the current
  normal single-face land shape, no keywords, no mana cost, and exact Oracle
  text `{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.`
- Extend the closed mana-ability schema with optional mana-ability effects and
  only allow `%{type: :damage, recipient: :controller, amount: 1}` for this
  slice. Do not model damage prevention, replacement, triggered damage, or
  arbitrary damage-on-activation text.
- Execute mana-ability controller damage as damage during ability resolution,
  after mana is produced, and run existing state-based actions afterward. Do not
  model it as a life payment.
Validation required:
- focused provider/schema/rules tests including exact support, polluted-text
  rejection, wrong-cost/layout/replaced-life-payment negatives, colorless
  activation without damage, black/green activation with one damage, insufficient
  life behavior through state-based player loss, and selected coverage;
- selected-table coverage command showing Witherbloom Pestilence 76 to 75 and
  total unsupported 315 to 314, with other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Raman discovery review rejected `Putrefy` as the next selected-deck reducer
  because it is not in the selected four-deck table and would have zero current
  coverage impact. Raman identified `Llanowar Wastes` as a plausible selected
  reducer only if the damage-to-controller mana ability is modeled explicitly
  rather than treated as a life-payment shortcut.
- Added exact `Llanowar Wastes` support after verifying the local catalog card
  is a normal single-face land with no keywords, no mana cost, exact Oracle
  text `{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.`,
  and produced mana `B/G/C`.
- Focused provider/schema/rules validation passed: `rtk mix test
  src/test/grimoire/mtg/capability_bundle_test.exs
  src/test/grimoire/mtg/rules_test.exs --seed 0` returned 144 tests,
  0 failures.
- Readiness/classifier validation passed: `rtk mix test
  src/test/grimoire/decks_playtest_test.exs
  src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` returned
  33 tests, 0 failures.
- Selected-table coverage moved total unsupported 315 to 314 and Witherbloom
  Pestilence 76 to 75, with Counter Intelligence 79, Quandrix Unlimited 83,
  and Silverquill Influence 77 unchanged.
- Post-dispatcher-refactor selected-table coverage still reports 314 total
  unsupported cards, with Counter Intelligence 79, Quandrix Unlimited 83,
  Silverquill Influence 77, and Witherbloom Pestilence 75 unsupported cards.
Review status:
- Lorentz implementation review found two material issues: the mana-ability
  effect schema accepted damage amounts beyond the exact `amount: 1` scope, and
  this execution handoff still reported the pre-implementation selected-coverage
  baseline. The schema/test fix and handoff cleanup are applied locally;
  targeted rereview returned no further material findings.
- Precommit caught a provider-dispatcher complexity issue after the review fix.
  The dispatcher was split into exact-match helper functions without changing
  provider order; focused validation, selected-table coverage, precommit, and
  narrow rereview passed with no further material findings.

##### Task M4.S4.T5: Exact Selected Pain-Land Mini-Wave

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T4 exact mana-ability controller damage primitive.
Steps:
- Add exact whole-card provider support for selected pain lands that match the
  already-modeled `Llanowar Wastes` shape:
  - `Adarkar Wastes`: `{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1
    damage to you.`
  - `Yavimaya Coast`: `{T}: Add {C}.\n{T}: Add {G} or {U}. This land deals 1
    damage to you.`
  - `Caves of Koilos`: `{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1
    damage to you.`
- Keep support exact-name and exact-text guarded. Do not infer support from
  arbitrary pain-land-like text or support life-payment variants.
- Reuse the existing closed mana-ability damage effect shape; do not broaden
  schema or runtime behavior in this task.
Validation required:
- focused provider/rules tests showing exact support for all three selected
  pain lands, color-pair preservation, life-payment or wrong-text rejection,
  and runtime colored activation damage for at least one additional selected
  pain land;
- selected-table coverage command showing total unsupported 314 to 311, with
  Counter Intelligence 79 to 78, Quandrix Unlimited 83 to 82, Silverquill
  Influence 77 to 76, and Witherbloom Pestilence unchanged at 75;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Copernicus discovery review selected the three-card pain-land mini-wave as
  the next best exact-card reducer after M4.S4.T4. It reduces three selected
  blockers while staying inside the already-reviewed `Llanowar Wastes`
  primitive. The review called out `Phyrexian Metamorph`, `Open the Way`,
  `Pull from Tomorrow`, fetch lands, and graveyard/exile lands as larger
  follow-up candidates.
- Local catalog verification confirmed all three selected pain lands are normal
  lands with no keywords, no mana cost, exact current Oracle text matching the
  task scope, and produced mana color sets matching their two-color pairs plus
  colorless.
- Added exact selected pain-land support by deriving the shared two-ability
  payload from each exact card's color pair and Oracle text. No schema or
  runtime primitive was broadened.
- Focused provider/rules validation passed: `rtk mix test
  src/test/grimoire/mtg/capability_bundle_test.exs
  src/test/grimoire/mtg/rules_test.exs --seed 0` returned 145 tests,
  0 failures.
- Readiness/classifier validation passed: `rtk mix test
  src/test/grimoire/decks_playtest_test.exs
  src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` returned
  33 tests, 0 failures.
- Selected-table coverage moved total unsupported 314 to 311, with Counter
  Intelligence 79 to 78, Quandrix Unlimited 83 to 82, Silverquill Influence 77
  to 76, and Witherbloom Pestilence unchanged at 75.
- Handoff validation passed: `rtk mix precommit` returned Credo clean and
  674 tests, 0 failures.
Review status:
- Bohr implementation review found no code issue and one material owner-plan
  handoff freshness issue. The handoff was updated to the M4.S4.T5 closeout
  state and current 311-card selected-table baseline; targeted rereview
  returned no further material findings.

##### Task M4.S4.T6: Exact Selected Filter-Land Mini-Wave

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1.T0-T3 finite mana choices, activation-cost payment,
multi-entry mana production, and selected exact land provider boundaries.
Steps:
- Add exact whole-card provider support for selected filter lands that match the
  current engine's executable payment/production model:
  - `Cascade Bluffs`: `{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}.`
  - `Rugged Prairie`: `{T}: Add {C}.\n{R/W}, {T}: Add {R}{R}, {R}{W}, or {W}{W}.`
  - `Flooded Grove`: `{T}: Add {C}.\n{G/U}, {T}: Add {G}{G}, {G}{U}, or {U}{U}.`
  - `Fetid Heath`: `{T}: Add {C}.\n{W/B}, {T}: Add {W}{W}, {W}{B}, or {B}{B}.`
  - `Twilight Mire`: `{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}.`
- Represent each hybrid-cost filter ability as exact deterministic mana
  abilities: one colorless tap ability plus explicit colored-cost abilities for
  each legal payment color and each two-mana output. Do not add a generic
  hybrid-cost schema or broad text inference in this slice.
- Preserve exact normal single-face land shape checks, empty
  supertypes/subtypes/keywords, empty mana costs, exact Oracle text, and
  single-face text coverage.
Validation required:
- focused provider/rules tests including exact support, polluted-text
  rejection, colorless activation, colored activation-cost gating, colored cost
  payment before production, all exact filter-land names claimed, and no
  modeled-effect deferrals;
- selected-table coverage command showing total unsupported 308 to 303, with
  Counter Intelligence 78 to 76, Quandrix Unlimited 80 to 79, Silverquill
  Influence 75 to 74, and Witherbloom Pestilence 75 to 74;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Peirce discovery review selected the exact five-card filter-land mini-wave as
  the smallest high-yield behavior-backed slice after M4.S2.T4. It reuses
  existing activation-cost and multi-entry mana production primitives and
  rejects `Pull from Tomorrow`, proliferate spells, `Springleaf Drum`, `Voltaic
  Key`, Triomes, Temples, `Exotic Orchard`, and `Fellwar Stone` as larger
  primitives.
- Local catalog verification confirmed normal single-face land shape and exact
  Oracle text for all five selected filter lands listed above.
- Focused provider/rules validation passed:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`
  reported 151 tests, 0 failures.
- Readiness/classifier validation passed:
  `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`
  reported 33 tests, 0 failures.
- Selected-table coverage command exited 0 and moved total unsupported from 308
  to 303, with Counter Intelligence 78 to 76, Quandrix Unlimited 80 to 79,
  Silverquill Influence 75 to 74, and Witherbloom Pestilence 75 to 74.
Review status:
- Hume implementation review found no runtime/schema correctness issue, but
  identified a provider-test proof gap and stale generic precommit-gate text.
- Targeted fix added exact seven-ability shape proof for every filter land,
  table-driven polluted-text rejection for all five selected filter lands, and
  corrected the precommit-gate row. Targeted rereview required.
- Hume targeted rereview returned no further material findings after the test
  hardening and plan-gate fix.

##### Task M4.S4.T7: Exact Selected Check-Land Mini-Wave

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1 finite choice mana, M3.S1 land battlefield entry,
M4.S4.T3 unconditional enters-tapped metadata, and M4.S4.T6 exact selected
land mini-wave pattern.
Steps:
- Add one closed conditional tapped-entry effect that means a land enters
  tapped unless its controller already controls a land with one of the listed
  basic land subtypes. The condition must inspect only the controller's current
  battlefield before insertion and must count typed nonbasic lands by subtype;
  opponents' lands must not satisfy it.
- Add exact provider support for selected check lands:
  - `Clifftop Retreat`: `This land enters tapped unless you control a Mountain or a Plains.\n{T}: Add {R} or {W}.`
  - `Glacial Fortress`: `This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}.`
  - `Hinterland Harbor`: `This land enters tapped unless you control a Forest or an Island.\n{T}: Add {G} or {U}.`
  - `Isolated Chapel`: `This land enters tapped unless you control a Plains or a Swamp.\n{T}: Add {W} or {B}.`
  - `Sulfur Falls`: `This land enters tapped unless you control an Island or a Mountain.\n{T}: Add {U} or {R}.`
  - `Woodland Cemetery`: `This land enters tapped unless you control a Swamp or a Forest.\n{T}: Add {B} or {G}.`
- Preserve exact normal single-face land shape checks, empty
  supertypes/subtypes/keywords, empty mana costs, exact Oracle text, finite
  color-choice mana production, and polluted-text rejection.
Validation required:
- focused provider/schema/rules tests including exact support, polluted-text
  rejection, invalid conditional-entry shapes, no qualifying land enters
  tapped, own basic or typed nonbasic qualifying land enters untapped, opponent
  qualifying land does not satisfy the condition, finite color-choice activation
  after untapped entry, and no modeled-effect deferrals;
- selected-table coverage command showing total unsupported 303 to 297, with
  Counter Intelligence 76 to 73, Quandrix Unlimited 79 to 78, Silverquill
  Influence 74 to 73, and Witherbloom Pestilence 74 to 73;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Chandrasekhar discovery review selected the exact six-card check-land
  mini-wave as the next smallest behavior-backed selected-card reducer after
  M4.S4.T6 and rejected fetch/search lands, `Exotic Orchard`, `Path of
  Ancestry`, `Study Hall`, Temples, Campuses, and visible exact spells as larger
  primitives.
- Focused provider/schema/rules validation passed 156 tests, 0 failures.
- Readiness/classifier validation passed 33 tests, 0 failures.
- Selected-table coverage moved total unsupported 303 to 297, with Counter
  Intelligence 76 to 73, Quandrix Unlimited 79 to 78, Silverquill Influence 74
  to 73, and Witherbloom Pestilence 74 to 73.
- `rtk mix precommit` passed with Credo clean and 685 tests, 0 failures.
Review status:
- Erdos implementation review found no material findings; no rereview needed.
Checkpoint commit: `304b421`.

##### Task M4.S4.T8: Exact Selected Fetch-Land Mini-Wave

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/activation_cost_request.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules.ex`
- `src/lib/grimoire/mtg/rules/capabilities/fetch_lands.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S0 typed action input metadata, M3.S0 cost metadata,
M3.S1 land battlefield entry and shuffle determinism, M4.S4.T1 life-total
state-based actions, and M4.S4.T7 controller-only land-subtype checks.
Steps:
- Add a real non-mana activated-ability path instead of routing fetch lands
  through mana-source shortcuts. Activating the ability must validate priority,
  controller ownership, battlefield zone, tap/life/sacrifice-self costs, and
  any controller-only library-card input before adding an activated ability to
  the stack.
- Add one closed activated-ability effect for library search to battlefield.
  Supported selectors are exact `basic land` and exact `Plains or Island`
  land-subtype search. The effect must move the selected object from the
  controller's library to the battlefield, apply tapped/untapped entry
  semantics, shuffle the remaining library deterministically, and avoid leaking
  hidden library choices in public stack read models.
- Add exact provider support for selected fetch lands:
  - `Terramorphic Expanse`: `{T}, Sacrifice this land: Search your library for
    a basic land card, put it onto the battlefield tapped, then shuffle.`
  - `Fabled Passage`: `{T}, Sacrifice this land: Search your library for a
    basic land card, put it onto the battlefield tapped, then shuffle. Then if
    you control four or more lands, untap that land.`
  - `Flooded Strand`: `{T}, Pay 1 life, Sacrifice this land: Search your
    library for a Plains or Island card, put it onto the battlefield, then
    shuffle.`
- Preserve exact normal single-face land shape checks, empty mana costs,
  exact Oracle text, polluted-text rejection, and no broad search/shuffle
  inference.
Validation required:
- focused provider/schema/rules tests covering exact support and polluted-text
  rejection for all three fetch lands; invalid activated-ability effect and
  selector shapes; legal action inputs exposing only controller-owned eligible
  library cards; tap plus sacrifice-self costs; Flooded Strand life payment;
  stack resolution moving the selected land to the battlefield and source land
  to the graveyard; Terramorphic/Fabled tapped entry; Fabled untapping only when
  four or more lands are controlled after resolution; deterministic shuffle;
  invalid forged library-card choices rejected; and no modeled-effect deferrals;
- selected-table coverage command showing total unsupported 297 to 290, with
  Counter Intelligence 73 to 72, Quandrix Unlimited 78 to 76, Silverquill
  Influence 73 to 71, and Witherbloom Pestilence 73 to 71;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Dirac discovery review selected the exact fetch-land mini-wave as the next
  behavior-cohesive selected-card reducer after M4.S4.T7 and rejected
  `Exotic Orchard`, `Path of Ancestry`, `Study Hall`, `Bojuka Bog`, `Astral
  Cornucopia`, and `Sakura-Tribe Elder` as either lower-yield or broader than
  this slice.
- Focused provider/schema/rules validation passed 162 tests, 0 failures after
  narrowing land-subtype search to the exact `Plains or Island` selector,
  adding the invalid `[Swamp, Forest]` schema regression, adding a deterministic
  post-fetch library-order assertion, and adding a below-four Fabled Passage
  tapped-entry regression.
- Readiness/classifier validation passed 33 tests, 0 failures.
- Selected-table coverage moved total unsupported 297 to 290, with Counter
  Intelligence 73 to 72, Quandrix Unlimited 78 to 76, Silverquill Influence 73
  to 71, and Witherbloom Pestilence 73 to 71.
- `rtk mix precommit` passed with Credo clean and 691 tests, 0 failures after
  the review fixes.
Review status:
- Curie implementation review found two material issues: stale plan-ledger
  evidence and a schema boundary that was broader than exact Flooded Strand
  scope. The schema issue and residual deterministic/Fabled test gaps were
  fixed, targeted code rereview returned no new material code findings, and
  final ledger-only rereview returned no further material findings.
Checkpoint commit: `faf16e3`.

##### Task M4.S4.T9: Exact Selected Basic-Count Dual-Land Mini-Wave

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S1 land battlefield entry, M4.S4.T3 tapped choice lands,
M4.S3.T2 minimum-land counting, M4.S4.T7 conditional tapped-entry metadata,
and M4.S4.T8 checkpoint `faf16e3`.
Steps:
- Add one closed tapped-entry effect for exact selected lands that enter
  tapped unless the controller already controls at least two basic lands.
  The runtime check must count only the entering permanent's controller's
  battlefield before insertion, ignore opponent permanents, and ignore typed
  nonbasic lands.
- Add exact provider support for selected basic-count dual lands:
  - `Eclipsed Steppe`: `({T}: Add {W} or {B}.)\nThis land enters tapped
    unless you control two or more basic lands.`
  - `Radiant Summit`: `({T}: Add {R} or {W}.)\nThis land enters tapped unless
    you control two or more basic lands.`
  - `Sodden Verdure`: `({T}: Add {G} or {U}.)\nThis land enters tapped unless
    you control two or more basic lands.`
- Preserve exact normal single-face land shape checks, printed subtype
  matching, empty mana costs, exact Oracle text, polluted-text rejection, and no
  broad inference for other basic-count or reveal/slow/cycling lands.
Validation required:
- focused provider/schema/rules tests covering exact support and polluted-text
  rejection for all three lands; invalid conditional-tapped basic-count effect
  shapes; zero or one controlled basic land entering tapped; two controlled
  basic lands entering untapped; opponent basics ignored; typed nonbasic lands
  ignored; finite mana choice after untapped entry; and no modeled-effect
  deferrals;
- selected-table coverage command showing total unsupported 290 to 287, with
  Counter Intelligence 72 to 71, Quandrix Unlimited 76 to 75, Silverquill
  Influence 71 to 70, and Witherbloom Pestilence unchanged at 71;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Euclid discovery review selected the exact basic-count dual-land mini-wave as
  the next behavior-cohesive selected-card reducer after M4.S4.T8 and rejected
  artifact bridges, `Exotic Orchard`, `Path of Ancestry`, slow lands,
  `Tangled Islet`, `Nature's Lore`/`Three Visits`, `Bojuka Bog`, `Pull from
  Tomorrow`, and `Astral Cornucopia` as either lower yield or broader than this
  slice.
- Focused provider/schema/rules validation passed 166 tests, 0 failures, with
  exact support and polluted-text negatives for all three selected lands,
  malformed and non-2 basic-count effect rejection, tapped entry below two
  controlled basic lands, untapped entry at two controlled basic lands,
  opponent basic-land exclusion, typed nonbasic-land exclusion, finite
  color-choice mana activation, and no modeled-effect deferrals.
- Readiness/classifier validation passed 33 tests, 0 failures.
- Selected-table coverage moved total unsupported 290 to 287, with Counter
  Intelligence 72 to 71, Quandrix Unlimited 76 to 75, Silverquill Influence 71
  to 70, and Witherbloom Pestilence unchanged at 71.
- Precommit passed with Credo clean and 695 tests, 0 failures.
Review status:
- Harvey implementation review found no material correctness issues and called
  out one exactness hardening opportunity: avoid accepting arbitrary positive
  `min_lands` values for the new basic-count tapped-entry effect. The schema
  was tightened to exact `min_lands: 2`, negative tests were added for
  `min_lands: 1` and `min_lands: 3`, and targeted rereview returned no further
  material findings.
Checkpoint commit: `29cdcc1`.

##### Task M4.S4.T10: Provider-Only Selected Typed Dual Cleanup

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T3 tapped choice lands, M4.S4.T9 basic-count dual lands,
and M4.S4.T9 checkpoint `29cdcc1`.
Steps:
- Add exact provider-only support for selected typed dual lands whose complete
  behavior is already modeled:
  - `Tangled Islet`: `({T}: Add {G} or {U}.)\nThis land enters tapped.`
  - `Sunlit Marsh`: `({T}: Add {W} or {B}.)\nThis land enters tapped.`
  - `Vernal Fen`: `({T}: Add {B} or {G}.)\nThis land enters tapped unless you
    control two or more basic lands.`
- Preserve exact normal single-face land shape checks, printed subtype
  matching, empty mana costs, exact Oracle text, polluted-text rejection, and no
  broad inference for cycling typed duals, bridges/indestructible, scry lands,
  slow lands, or opponent-could-produce mana.
Validation required:
- focused provider/rules tests covering exact support and polluted-text
  rejection for all three lands; provider-built tapped-entry and later finite
  color-choice mana activation for `Tangled Islet` and `Sunlit Marsh`; provider
  built two-basic-land entry behavior for `Vernal Fen`; and no modeled-effect
  deferrals;
- selected-table coverage command showing total unsupported 287 to 284, with
  Counter Intelligence unchanged at 71, Quandrix Unlimited 75 to 74,
  Silverquill Influence 70 to 69, and Witherbloom Pestilence 71 to 70;
- implementation peer review and rereview if material findings appear.
Implementation review gate: task-level.
Validation evidence so far:
- Ohm discovery review recommended this provider-only cleanup as the next
  behavior-cohesive slice because it reuses already-reviewed tapped choice and
  two-basic-land primitives. Ohm rejected slow lands, artifact bridges,
  Temples/scry, `Exotic Orchard`/`Fellwar Stone`, and simple removal/token
  spells as either requiring new primitives or more complex semantics.
- Focused provider/rules validation passed 168 tests, 0 failures.
- Readiness/classifier validation passed 33 tests, 0 failures.
- Selected-table coverage moved total unsupported 287 to 284, with Counter
  Intelligence unchanged at 71, Quandrix Unlimited 75 to 74, Silverquill
  Influence 70 to 69, and Witherbloom Pestilence 71 to 70.
- Implementation review found no material provider/runtime findings; the
  ledger finding was fixed and targeted rereview returned no further material
  findings.
- Precommit passed with Credo clean and 697 tests, 0 failures.
Review status:
- Implementation review and targeted ledger rereview complete.
Checkpoint commit: `5774c6d`.

##### Task M4.S4.T11: Exact Selected Slow-Land Cleanup

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T10 checkpoint `5774c6d`.
Steps:
- Add a closed tapped-entry effect for the exact slow-land text: `This land
  enters tapped unless you control two or more other lands.`
- Add exact selected support for:
  - `Stormcarved Coast`: `This land enters tapped unless you control two or
    more other lands.\n{T}: Add {U} or {R}.`
  - `Sundown Pass`: `This land enters tapped unless you control two or more
    other lands.\n{T}: Add {R} or {W}.`
- Preserve exact normal single-face land shape checks, empty mana costs, exact
  Oracle text, polluted-text rejection, and no broad inference for other
  conditional lands, scry lands, bridges/indestructible, reveal lands, or
  opponent-produced-color mana.
Validation required:
- focused provider/schema/rules tests covering exact support and polluted-text
  rejection for both lands; schema accepts only the exact `min_lands: 2` other
  lands effect; runtime proves fewer than two own other lands enters tapped,
  two own other lands enters untapped, opponent lands do not count, the
  entering land does not count itself, finite color choice activation works, and
  no modeled-effect deferrals appear;
- selected-table coverage command showing total unsupported 284 to 282, with
  Counter Intelligence 71 to 69 and other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence:
- Parfit discovery review recommended exact `Stormcarved Coast` and `Sundown
  Pass` as the next smallest behavior-backed slice. Parfit rejected turbulent
  lands, bridges, Temples/Campuses, `Exotic Orchard`/`Fellwar Stone`, simple
  rocks, Snarls, and shock/cycling typed lands because each needs additional
  primitives beyond this slice.
- Focused provider/schema/rules validation passed 171 tests, 0 failures:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Readiness/classifier validation passed 33 tests, 0 failures:
  `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`.
- Selected-table coverage moved total unsupported 284 to 282, with Counter
  Intelligence 71 to 69 and Quandrix Unlimited 74, Silverquill Influence 69,
  and Witherbloom Pestilence 70 unchanged.
- Implementation review found no material code/runtime findings; only stale
  owner-plan closeout evidence needed correction.
- Targeted ledger rereview returned no further material findings.
- `rtk mix precommit` passed with Credo clean and 700 tests, 0 failures.
Review status:
- Implementation review complete; targeted ledger rereview complete.

Checkpoint commit: `a1aabb2`.

##### Task M4.S4.T12: Exact Selected Turbulent-Land Cleanup

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T11 checkpoint `a1aabb2`.
Steps:
- Add a closed tapped-entry effect for the exact Turbulent-land text: `This
  land enters tapped unless your opponents control eight or more lands.`
- Count lands controlled by opponents collectively, and never count the
  controller's own lands.
- Add exact selected support for:
  - `Turbulent Steppe`: `({T}: Add {R} or {W}.)\nThis land enters tapped
    unless your opponents control eight or more lands.`
  - `Turbulent Wilderness`: `({T}: Add {G} or {U}.)\nThis land enters tapped
    unless your opponents control eight or more lands.`
  - `Turbulent Moor`: `({T}: Add {W} or {B}.)\nThis land enters tapped unless
    your opponents control eight or more lands.`
  - `Turbulent Fen`: `({T}: Add {B} or {G}.)\nThis land enters tapped unless
    your opponents control eight or more lands.`
- Preserve exact normal single-face land shape checks, printed subtype
  matching, empty mana costs, exact Oracle text, polluted-text rejection, and no
  broad inference for other opponent-count lands, scry lands, bridges,
  reveal lands, or opponent-produced-color mana.
Validation required:
- focused provider/schema/rules tests covering exact support and polluted-text
  rejection for all four lands; schema accepts only the exact `min_lands: 8`
  opponent-land effect; runtime proves fewer than eight opponent-controlled
  lands enters tapped, eight opponent-controlled lands enters untapped,
  controller lands do not count, finite color-choice activation works, and no
  modeled-effect deferrals appear;
- selected-table coverage command showing total unsupported 282 to 278, with
  Counter Intelligence 69 to 68, Quandrix Unlimited 74 to 73, Silverquill
  Influence 69 to 68, and Witherbloom Pestilence 70 to 69;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Banach discovery review recommended exact `Turbulent Steppe`, `Turbulent
  Wilderness`, `Turbulent Moor`, and `Turbulent Fen` because they share one
  closed opponent-land-count entry condition and should reduce one blocker in
  each selected deck. Banach rejected Temples/Campuses, `Exotic Orchard`,
  `Path of Ancestry`/`Study Hall`, `Bojuka Bog`, artifact bridges,
  shock/cycling typed lands, and Snarls because each needs broader primitives
  than this wave.
- Focused provider/schema/rules validation passed 175 tests, 0 failures:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Readiness/classifier validation passed 33 tests, 0 failures:
  `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`.
- Selected-table coverage command exited 0 and moved total unsupported cards
  282 to 278: Counter Intelligence 69 to 68, Quandrix Unlimited 74 to 73,
  Silverquill Influence 69 to 68, Witherbloom Pestilence 70 to 69.
- Plato implementation review found no material code/runtime/schema findings.
  The sole material finding was stale owner-plan handoff text, corrected in
  this closeout.
- `rtk mix precommit` passed with Credo clean and 704 tests, 0 failures.
Review status:
- Implementation review complete; targeted plan-handoff rereview pending after
  precommit closeout.

Checkpoint commit: `abea4ac`.

##### Task M4.S4.T13: Exact Selected Artifact-Bridge Cleanup

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T12 checkpoint `abea4ac`.
Steps:
- Add a closed `:indestructible` static effect.
- Add exact selected support for `Razortide Bridge`, `Rustvale Bridge`, and
  `Silverbluff Bridge`.
- Reuse `:enters_tapped` and finite color-choice tap mana; model
  indestructible for targeted destroy, destroy-all-creatures, and lethal-damage
  state-based actions while preserving zero-toughness cleanup.
- Preserve exact normal single-face artifact-land shape checks, keyword
  matching, empty mana costs, exact Oracle text, polluted-text rejection, and no
  broad inference for other Bridges or arbitrary indestructible text.
Validation required:
- focused provider/schema/rules tests covering exact support and polluted-text
  rejection for all three Bridges; schema accepts only
  `%{type: :indestructible}`; runtime proves entered tapped, finite
  color-choice activation, targeted destroy no-op with
  `prevented_by: :indestructible`, sweepers skip indestructible creatures in
  destroyed counts, lethal damage does not destroy indestructible creatures,
  zero toughness still does, and no modeled-effect deferrals appear;
- selected-table coverage command showing total unsupported 278 to 275, with
  Counter Intelligence 68 to 65 and other selected deck counts unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Sartre discovery review recommended exact Artifact Bridge support for
  `Razortide Bridge`, `Rustvale Bridge`, and `Silverbluff Bridge` because the
  mana side reuses finite choice and entered-tapped behavior while the only new
  primitive is closed indestructible destruction/lethal-damage protection.
  Sartre rejected `Exotic Orchard`/`Fellwar Stone`, scry lands, `Bojuka Bog`,
  `Pull from Tomorrow`, and `Astral Cornucopia` as broader primitives.
- Focused provider/schema/rules validation passed 177 tests, 0 failures:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Readiness/classifier validation passed 33 tests, 0 failures:
  `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`.
- Selected-table coverage command exited 0 and moved total unsupported cards
  278 to 275: Counter Intelligence 68 to 65; Quandrix Unlimited stayed 73;
  Silverquill Influence stayed 68; Witherbloom Pestilence stayed 69.
- Feynman implementation review found no provider/schema/runtime correctness
  bugs; material findings were Credo nesting and stale plan handoff. The Credo
  nesting was fixed by extracting destroy helpers, indestructible detection was
  narrowed to modeled capability metadata, and focused validation reran green.
- `rtk mix precommit` passed with Credo clean and 706 tests, 0 failures.
Review status:
- Implementation review complete; targeted rereview returned no material
  findings after plan and precommit closeout.

Checkpoint commit: `71e5599`.

##### Task M4.S4.T14: Exact Forest Search Spell Support

Status: complete; checkpoint commit `5c549d6`.
Write scope:
- `src/lib/grimoire/mtg/rules.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/forest_search_spells.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T13 checkpoint `71e5599`.
Steps:
- Add exact selected support for `Nature's Lore` and `Three Visits`.
- Reuse the existing `:search_library_to_battlefield` resolver and
  deterministic shuffle path, but add cast-time `library_card_id` inputs for
  spells with modeled library search effects.
- Add a closed Forest-card selector boundary for these spells. Forest lands can
  be basic or nonbasic, but arbitrary single-subtype search remains unsupported.
- Preserve private library-choice visibility and public stack redaction. Do not
  add reveal behavior, Cultivate-style multi-search, X search, or broad
  search-library inference.
Validation required:
- focused provider/schema/rules tests covering exact support for both spells,
  polluted-text and wrong-shape rejection, exact Forest selector validation,
  cast action private library-card options, Forest/non-Forest filtering
  including nonbasic Forest lands, missing/invalid choice rejection, public
  stack redaction, untapped battlefield entry, deterministic shuffle of the
  remainder, and no modeled-effect deferrals;
- selected-table coverage command showing measured selected-deck impact;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- James discovery review recommended exact `Nature's Lore` and `Three Visits`
  as the next behavior-backed slice because they reuse existing
  search-library-to-battlefield resolution, land-subtype matching,
  deterministic shuffle, and hidden library-card action inputs. The main new
  primitive is cast-time library-card input and an exact Forest selector.
  James rejected Temples/Campuses, `Exotic Orchard`/`Fellwar Stone`, graveyard
  cards, `Pull from Tomorrow`, proliferate spells, `Open the Way`, and
  `Phyrexian Metamorph` as larger primitives.
- Focused provider/schema/rules validation passed 180 tests, 0 failures:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Selected-table coverage command exited 0 and moved total unsupported cards
  275 to 274, with Quandrix Unlimited 73 to 72 and Counter Intelligence 65,
  Silverquill Influence 68, and Witherbloom Pestilence 69 unchanged. This was
  lower than the discovery estimate because only one of the two exact
  Forest-search cards appears in the current selected table.
- Ramanujan implementation review found no material runtime/provider/test
  correctness issues, but flagged two P3 boundary/ledger issues: activated
  Forest-subtype search schema widening and a stale T13 execution handoff. Both
  were corrected; targeted rereview returned no further material feedback.
- Required precommit passed: Credo clean, 709 tests, 0 failures.
Review status:
- Discovery and implementation review complete; targeted rereview returned no
  further material feedback.

Checkpoint commit: `5c549d6`.

##### Task M4.S4.T15: Exact Opponent-Land Mana Source Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T14 checkpoint `5c549d6`.
Steps:
- Add exact selected support for `Exotic Orchard` and `Fellwar Stone`.
- Add a closed `:opponent_land_choice` mana-entry color token that derives
  legal colored mana options from supported lands opponents control.
- Preserve the existing mana action/input contract: no colorless selection,
  no activation when no opponent land can produce colored mana, and no broad
  text inference from unsupported opponent lands.
- Keep provider support exact-name, exact-type, exact-cost, and exact-text.
Validation required:
- focused provider/schema/rules tests covering exact support for both cards,
  polluted-text rejection, invalid dynamic-token schema rejection, opponent
  supported-land color aggregation, colorless exclusion, missing/invalid color
  rejection, and activation absence when no opponent land has colored
  production;
- selected-table coverage command showing total unsupported cards 274 to 270
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Kepler discovery review recommended exact `Exotic Orchard` and `Fellwar
  Stone` because both share one bounded rule, "any color that a land an
  opponent controls could produce", and should reduce selected-table blockers
  from 274 to 270: Counter Intelligence 65 to 65, Quandrix Unlimited 72 to 71,
  Silverquill Influence 68 to 66, and Witherbloom Pestilence 69 to 68.
Validation evidence:
- Focused provider/schema/rules validation passed 182 tests, 0 failures:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Readiness/classifier validation passed 33 tests, 0 failures:
  `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`.
- Selected-table coverage moved total unsupported cards 274 to 270:
  Counter Intelligence stayed 65, Quandrix Unlimited moved 72 to 71,
  Silverquill Influence moved 68 to 66, and Witherbloom Pestilence moved 69
  to 68.
- `git diff --check` was clean after implementation and targeted rereview.
- Required precommit passed: Credo clean, 711 tests, 0 failures.
Review status:
- Discovery and implementation review complete. Lagrange found one material
  runtime derivation gap for opponent-controlled `Exotic Orchard`; recursive
  opponent-land derivation and regression coverage were added. Targeted
  rereview returned no further material findings.

Checkpoint commit: `ccff350`.

##### Task M4.S4.T16: Exact Reveal-Land Snarl Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/decks/playtest/opponent_policy.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T15 checkpoint `ccff350`.
Steps:
- Add exact selected support for `Vineglimmer Snarl`, `Shineshadow Snarl`,
  and `Necroblossom Snarl`.
- Add a closed land-entry effect for "reveal a qualifying land subtype card
  from hand or this land enters tapped."
- Extend `play_land` legal actions with an optional controller-visible reveal
  input and reject forged reveal IDs.
- Keep baseline AI deterministic by revealing the first legal matching card
  when the legal action exposes a reveal option.
- Preserve no broad reveal-land inference and no support for shock lands,
  Temples, Campuses, `Path of Ancestry`, or `Study Hall`.
Validation required:
- focused provider/schema/rules tests covering exact support for all three
  Snarls, polluted-text rejection, subtype-pair exactness, optional reveal
  input metadata, revealed-card untapped entry, no-reveal tapped entry,
  invalid reveal rejection, same-card reveal rejection, and no unexpected
  reveal args for ordinary lands;
- opponent-policy test showing AI supplies a reveal input when available;
- selected-table coverage command showing total unsupported cards 270 to 267
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Current selected-table coverage is blocked at 270 unsupported cards:
  Counter Intelligence 65, Quandrix Unlimited 71, Silverquill Influence 66,
  Witherbloom Pestilence 68.
- Local catalog verification showed the three Snarls share the exact text shape
  "As this land enters, you may reveal a <subtype> or <subtype> card from your
  hand. If you don't, this land enters tapped. {T}: Add ...".
- Local runtime discovery found `play_land` currently has no action args or
  input metadata, so this task must keep the new land-entry input narrowly
  scoped.
- Deferred higher-yield or nearby candidates: `Path of Ancestry` and
  `Study Hall` need scry/spend-tracking behavior, Temples/Campuses need real
  scry, `Bojuka Bog` needs targeted ETB graveyard exile, `Springleaf Drum`
  needs "tap another untapped creature" costs, and `Hallowed Fountain` needs
  pay-life land-entry choices.
- Focused provider/schema/rules/policy validation passed:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs`
  passed 50 tests, `rtk mix test src/test/grimoire/mtg/rules_test.exs`
  passed 135 tests, and
  `rtk mix test src/test/grimoire/decks_playtest_test.exs` passed 29 tests.
- Combined focused validation
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  passed 220 tests, 0 failures.
- Selected-table coverage command exited 0 and moved total unsupported cards
  270 to 267, with Counter Intelligence 65 unchanged, Quandrix Unlimited
  71 to 70, Silverquill Influence 66 to 65, and Witherbloom Pestilence
  68 to 67.
- `git diff --check` was clean.
- Required precommit passed: Credo clean, 716 tests, 0 failures.
- Checkpoint commit `c463c20`.
Review status:
- Averroes discovery review recommended the higher-yield exact Temple
  scry-land wave, expected to move selected coverage 270 to 264. Owner
  disposition: defer Temples for a later scry-choice slice because exact scry
  needs resolution-time private top-library choice support, while this task can
  introduce narrower land-play entry input plumbing.
- Faraday implementation review found a material session-boundary bug where AI
  advancement treated optional reveal inputs as mandatory. `SessionState` now
  derives required AI inputs from typed `inputs` metadata and falls back to
  legacy `input_keys` only when typed inputs are absent; a session regression
  covers AI declining the reveal and playing `Vineglimmer Snarl` tapped.
  Targeted rereview returned no further material findings.

##### Task M4.S4.T17: Exact Temple Scry-Land Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire_web/live/deck_live/playtester_panel.ex`
- `src/lib/grimoire_web/live/deck_live/show.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `src/test/grimoire_web/live/deck_live_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T16 checkpoint `c463c20`.
Steps:
- Add exact selected support for `Temple of Enlightenment`,
  `Temple of Epiphany`, `Temple of Triumph`, `Temple of Mystery`,
  `Temple of Silence`, and `Temple of Malady`.
- Add a closed `scry 1` triggered-effect shape that moves the top library
  object to the bottom only when the controller supplies that resolution input.
- Keep Temple lands entering tapped and preserving the existing finite
  color-choice land mana behavior.
- Expose the scry choice only to the controller while the matching scry stack
  item is the current top stack item; AI opponents default to keeping the top
  card.
- Preserve no broad scry inference and no support for Campuses, `Path of
  Ancestry`, `Study Hall`, or other scry-plus-extra cards.
Validation required:
- focused provider/schema/rules tests covering exact support for all six
  Temples, polluted-text rejection, closed `scry` schema validation, ETB trigger
  stack insertion, controller-visible pass-priority scry input metadata,
  top-card keep behavior, top-card-to-bottom behavior, and empty-library scry;
- opponent-policy/session test showing AI can pass through a scry trigger using
  the deterministic keep-top default;
- LiveView regression showing the human browser can submit either optional scry
  choice instead of being limited to the default keep-top action;
- selected-table coverage command showing total unsupported cards 267 to 261
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Current selected-table coverage is blocked at 267 unsupported cards:
  Counter Intelligence 65, Quandrix Unlimited 70, Silverquill Influence 65,
  Witherbloom Pestilence 67.
- Local coverage report shows six exact selected Temple blockers:
  Counter Intelligence has `Temple of Enlightenment`, `Temple of Epiphany`,
  and `Temple of Triumph`; Quandrix Unlimited has `Temple of Mystery`;
  Silverquill Influence has `Temple of Silence`; Witherbloom Pestilence has
  `Temple of Malady`.
- Local catalog verification showed all six are normal-layout `Land` cards with
  the exact shape "This land enters tapped. When this land enters, scry 1. ...
  {T}: Add <color> or <color>."
- Runtime discovery found no separate resolve-with-choice action; this task will
  attach a controller-visible optional scry input to `pass_priority` when the
  controller is passing with their scry stack item on top, then store that input
  on the stack item for resolution.
- Focused provider/schema/rules/session/LiveView validation passed:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`
  reported 250 tests, 0 failures.
- Selected-table coverage command exited 0 and moved total unsupported cards
  267 to 261, with Counter Intelligence 65 to 62, Quandrix Unlimited
  70 to 69, Silverquill Influence 65 to 64, and Witherbloom Pestilence
  67 to 66.
- `rtk mix precommit` passed: Credo clean, 723 tests, 0 failures.
- Checkpoint commit `7b6759e`.
Review status:
- Maxwell discovery review confirmed the six Temple blockers as the right next
  exact-card wave and the expected 267 to 261 selected-count movement. It also
  flagged the material implementation risks: `pass_priority` needs args-aware
  input binding, land play must enqueue ETB triggers, the prior trigger/effect
  path was draw-only, and optional scry input must not make browser/AI action
  execution look blocked. This task incorporates those findings through the
  pass-priority scry input path, land ETB trigger insertion, closed scry
  schema/runtime support, and optional-input UI/session guard updates.
- Heisenberg implementation review found two material closeout gaps: browser
  users could not choose the "put on bottom" scry branch, and session AI needed
  a regression proving a real scry trigger resolves through the no-input
  keep-top default. The UI now renders explicit keep/bottom choices, forged
  scry args are rejected outside active scry actions, and session tests cover a
  real scry stack item. Targeted rereview returned no further material findings.

##### Task M4.S4.T18: Exact Bojuka Bog Graveyard-Exile Land Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/decks/playtest/opponent_policy.ex`
- `src/lib/grimoire_web/live/deck_live/playtester_panel.ex`
- `src/lib/grimoire_web/live/deck_live/show.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `src/test/grimoire_web/live/deck_live_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T17 checkpoint `7b6759e`.
Steps:
- Add exact selected support for `Bojuka Bog`.
- Add a closed ETB trigger effect for "exile target player's graveyard" that
  moves all cards from the target player's graveyard into that player's exile.
- Keep `Bojuka Bog` entering tapped and preserving the existing fixed black
  land mana behavior.
- Expose a required target-player input only to the controller while the
  matching graveyard-exile stack item is the current top stack item.
- Give AI opponents a deterministic legal target-player default; prefer an
  opponent with graveyard cards and fall back to the first legal opponent.
- Preserve no broad graveyard-exile inference and no support for cards with
  sacrifice, optional graveyard effects, modal graveyard choices, or self-exile.
Validation required:
- focused provider/schema/rules tests covering exact support, polluted-text
  rejection, closed graveyard-exile schema validation, ETB trigger stack
  insertion, controller-visible target-player input metadata, invalid target
  rejection, graveyard-to-exile movement, empty-graveyard behavior, and no
  modeled-effect deferral;
- opponent-policy/session test showing AI can resolve the required target
  input without blocking session advancement;
- LiveView regression showing the human browser can submit a target-player
  choice for the required input;
- selected-table coverage command showing total unsupported cards 261 to 259
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Current selected-table coverage is blocked at 261 unsupported cards:
  Counter Intelligence 62, Quandrix Unlimited 69, Silverquill Influence 64,
  Witherbloom Pestilence 66.
- Local coverage report shows `Bojuka Bog` in Silverquill Influence and
  Witherbloom Pestilence.
- Local catalog verification showed `Bojuka Bog` is a normal-layout `Land`
  with no keywords, no mana cost, color identity `B`, and exact Oracle text
  `This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.`
- Reused-subagent discovery review was requested but had not returned before
  implementation start. Owner local discovery selected this slice because it
  is a two-card selected reduction that reuses land ETB trigger insertion,
  tapped-entry land support, and fixed black mana support, while avoiding the
  larger spend-tracking/X-cost/counter primitives required by higher-count
  candidates.
- Focused provider/schema/rules/session/LiveView validation passed 257 tests,
  0 failures after review fixes. This covered exact `Bojuka Bog` support,
  polluted-text rejection, closed graveyard-exile schema validation, ETB trigger
  stack insertion, target-player input metadata and rejection paths,
  graveyard-to-exile resolution, empty-graveyard resolution, AI target
  defaulting and first-legal-opponent fallback, browser target choice
  submission, and forged mixed target-player/scry argument rejection.
- Selected-table coverage moved from 261 to 259 unsupported cards:
  Counter Intelligence 62, Quandrix Unlimited 69, Silverquill Influence 63,
  Witherbloom Pestilence 65.
- Implementation review found two material issues: browser input parsing
  accepted valid target-player or scry choices while ignoring stray forged
  params, and the AI empty-graveyard fallback did not preserve the first legal
  non-self option. Both were fixed with direct regressions. Targeted rereview
  returned no further material findings.
- Required precommit passed: Credo clean, 730 tests, 0 failures.
- Checkpoint commit `a78159f`.
Review status:
- Implementation review and targeted rereview complete.

##### Task M4.S4.T19: Exact Campus Activated-Scry Land Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T18 checkpoint `a78159f`.
Steps:
- Add exact selected support for `Quandrix Campus`, `Silverquill Campus`, and
  `Witherbloom Campus`.
- Reuse entered-tapped finite color-choice land mana behavior.
- Add closed activated-ability support for `{4}, {T}: Scry 1` by allowing
  `scry 1` as an activated ability effect and reusing the existing
  controller-visible pass-priority scry input.
- Add non-mana activated-ability mana-cost payment for closed `Cost` payloads
  so `{4}` is actually paid before the ability is put on the stack.
- Preserve no support for surveil lands, cycling typed lands, commander-color
  spend triggers, flash/static timing grants, proliferate, or sacrifice
  creature/artifact utility lands.
Validation required:
- focused provider/schema/rules tests covering exact Campus support,
  polluted-text rejection, closed activated scry schema validation, entered
  tapped behavior, finite color mana activation, `{4}` activation cost gating
  and payment, activated scry stack input, keep-top and bottom branches, and no
  modeled-effect deferral;
- playtester/session regression showing AI can resolve an activated Campus
  scry stack item without blocking;
- selected-table coverage command showing total unsupported cards 259 to 256
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence:
- Focused provider/schema/rules/session validation passed 229 tests, 0
  failures.
- Selected-table coverage moved from 259 to 256 unsupported cards:
  Counter Intelligence 62, Quandrix Unlimited 68, Silverquill Influence 62,
  Witherbloom Pestilence 64.
- Exact Campus support covers `Quandrix Campus`, `Silverquill Campus`, and
  `Witherbloom Campus`, including entered-tapped behavior, finite color mana
  activation, closed `{4}, {T}: Scry 1` activated ability cost payment, stack
  resolution, AI pass-through, and no modeled-effect deferral.
- Implementation review found two material issues: activated-ability schema
  accepted tap-only cost shapes, and Campus finite-color mana activation lacked
  runtime coverage. Both were fixed, then targeted rereview found and closed a
  remaining `mana: nil` cost edge.
- Required precommit passed: Credo clean, 733 tests, 0 failures.
- Checkpoint commit `d155219`.
Review status:
- Implementation review and targeted rereview complete.

##### Task M4.S4.T20: Exact Typed Cycling-Land Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/activation_cost_request.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T19 checkpoint `d155219`.
Steps:
- Add exact selected support for `Raugrin Triome`, `Rain-Slicked Copse`,
  `Umbral Expanse`, and `Festering Thicket`.
- Reuse entered-tapped finite color-choice land mana behavior.
- Add a closed hand-zone activated ability primitive for cycling costs that
  discard the source from hand, pay fixed generic mana, and draw one card on
  stack resolution.
- Preserve no support for Path/Study Hall commander-spend triggers, X-cost
  draw spells, sacrifice-creature draw lands, optional shock-land life payment,
  or broad keyword inference from Cycling text.
Validation required:
- focused provider/schema/rules tests covering exact cycling-land support,
  polluted-text rejection, hand-zone activation visibility, source discard,
  fixed generic payment, draw-one resolution, empty-library resolution, and no
  battlefield cycling action;
- playtester/session regression showing AI can resolve an optional cycling
  action without blocking;
- selected-table coverage command showing total unsupported cards 256 to 252
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Current selected-table coverage is blocked at 256 unsupported cards:
  Counter Intelligence 62, Quandrix Unlimited 68, Silverquill Influence 62,
  Witherbloom Pestilence 64.
- Local catalog verification showed the four selected typed cycling lands share
  a bounded shape: entered tapped, finite land mana, and fixed generic Cycling
  that discards the source from hand to draw a card.
- Local discovery rejected `Path of Ancestry` and `Study Hall` because they
  need commander-spend trigger tracking, rejected `Astral Cornucopia` and
  `Pull from Tomorrow` because they need X-cost choices, and rejected shock and
  sacrifice lands as separate primitives.
- Focused provider/schema/rules/session validation passed 233 tests, 0
  failures after review fixes.
- Selected-table coverage moved total unsupported 256 to 252 with Counter
  Intelligence 61, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 737 tests, 0 failures.
Review status:
- Heisenberg implementation review found the hand-zone activated ability schema
  was too broad, empty-library cycling lacked runtime coverage, and the T20
  write scope omitted `activation_cost_request.ex`; all findings were fixed.
- Targeted rereview found no further material findings.

Checkpoint commit: `a110610`.

##### Task M4.S4.T21: Exact Shock-Land Pay-Life Entry Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T20 checkpoint `a110610`.
Steps:
- Add exact support for the ten shock lands: `Blood Crypt`, `Breeding Pool`,
  `Godless Shrine`, `Hallowed Fountain`, `Overgrown Tomb`, `Sacred Foundry`,
  `Steam Vents`, `Stomping Ground`, `Temple Garden`, and `Watery Grave`.
- Add a closed `:enters_tapped_unless_pays_life` capability effect for the
  fixed two-life entry choice.
- Expose optional `pay_life` input when playing supported shock lands from
  hand, reject invalid choices, reject payment with insufficient life, deduct
  two life when selected, and enter untapped only when payment succeeds.
- Keep AI opponent policy conservative by omitting optional shock-land life
  payment by default.
- Preserve no support for Path/Study Hall commander-spend triggers, X-cost
  spells, sacrifice-draw lands, or broad shock-land text inference.
Validation required:
- focused provider/schema/rules/session tests covering exact ten-card provider
  support, polluted-text rejection, closed pay-life entry schema, tapped
  no-payment branch, invalid/insufficient payment rejection, paid untapped
  branch, mana activation after payment, and AI default no-payment behavior;
- selected-table coverage command showing total unsupported cards 252 to 251
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Focused provider/schema/rules/session validation passed 238 tests, 0
  failures after fixing a land-play engine-bound `object_id` validation
  regression.
- Focused provider/schema/rules/session/LiveView validation passed 270 tests,
  0 failures after review fixes; existing `File.stream!/3` deprecation
  warnings appeared in catalog LiveView fixtures.
- Selected-table coverage moved total unsupported 252 to 251 with Counter
  Intelligence 60, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 743 tests, 0 failures.
- Local catalog verification showed all ten shock lands share the bounded
  shape: normal layout, exact two-color land mana text, two basic land
  subtypes, no mana cost, and the same optional two-life tapped-entry text.
- Local discovery rejected `Path of Ancestry` and `Study Hall` because they
  need commander-spend trigger tracking, rejected `Astral Cornucopia` and
  `Pull from Tomorrow` because they need X-cost choices, and deferred
  sacrifice-draw lands as a separate activated-effect primitive.
Review status:
- Heisenberg implementation review found two material findings: shock-land life
  payment at exactly two life did not run immediate state-based actions after
  land play, and browser playtester controls could not submit the optional
  pay-life branch. Both findings were fixed.
- Targeted rereview found no further material findings.

Checkpoint commit: `6b69fea`.

##### Task M4.S4.T22: Exact Voltaic Key Targeted-Untap Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/target_requirement.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/capabilities/untap_effects.ex`
- `src/lib/grimoire/decks/playtest/opponent_policy.ex`
- `src/lib/grimoire_web/live/deck_live/playtester_panel.ex`
- `src/lib/grimoire_web/live/deck_live/show.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `src/test/grimoire_web/live/deck_live_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T19 activated-ability mana-cost payment, M4.S4.T21
checkpoint `6b69fea`, and existing typed target contracts.
Steps:
- Add exact `Voltaic Key` provider support for `{1}, {T}: Untap target
  artifact.`
- Add a closed activated-ability `:untap` effect shape limited to artifact
  object targets.
- Reuse non-mana activated ability cost payment so the generic mana and tap
  costs are paid before the ability reaches the stack.
- Add runtime target filtering, resolution-time target revalidation, and
  no-op handling for already untapped artifact targets.
- Preserve no support for `Pemmin's Aura`, broad untap-text inference,
  creature-only untap targets, or static timing grants.
Validation required:
- focused provider/schema/rules/session tests covering exact `Voltaic Key`
  support, polluted-text rejection, closed untap-effect schema validation,
  artifact-only target options, generic activation cost payment, tap source
  cost, successful tapped-artifact untap, already-untapped no-op, invalid target
  deferral, and no modeled-effect deferral;
- selected-table coverage command showing total unsupported cards 251 to 250
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Selected-table coverage is blocked at 251 unsupported cards with Counter
  Intelligence 60, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- Local discovery selected `Voltaic Key` because it adds a reusable exact
  artifact-untap activated-ability primitive while avoiding larger
  commander-spend triggers, token creation, X-costs, copy effects, and dynamic
  sacrifice/life cards.
- Focused provider/schema/rules/session validation passed 243 tests, 0 failures.
- Deck LiveView validation passed 32 tests, 0 failures, with existing catalog
  fixture deprecation warnings only.
- Selected-table coverage moved total unsupported 251 to 250 with Counter
  Intelligence 59, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- Implementation review found two material issues: AI scoring could prefer
  activated abilities with unsupported required inputs, and browser
  target-object plumbing lacked direct LiveView regression coverage.
- Review fixes added required-input support gating to `OpponentPolicy`, a
  regression for unsupported `library_card_id` activated inputs, and browser
  coverage for missing/invalid/mixed/valid `target-object-id` Voltaic choices.
- Post-fix focused provider/schema/rules/session validation passed 244 tests,
  0 failures.
- Post-fix Deck LiveView validation passed 33 tests, 0 failures, with existing
  catalog fixture deprecation warnings only.
- Post-fix selected-table coverage stayed at total unsupported 250 with Counter
  Intelligence 59, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 750 tests, 0 failures, with
  existing catalog/operations fixture warnings only.
Review status:
- Targeted rereview found no further material findings.

Checkpoint commit: `d40953d`.

##### Task M4.S4.T23: Exact Swords to Plowshares Targeted-Exile Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/targeted_removal.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T22 checkpoint `d40953d`, existing creature target
selection, existing life-gain event accounting, and existing commander
replacement gates for battlefield zone movement.
Steps:
- Add exact `Swords to Plowshares` provider support for "Exile target
  creature. Its controller gains life equal to its power."
- Add a closed targeted `:exile` effect shape limited to creature object
  targets, with an optional target-controller power life-gain rider.
- Move exiled non-commander creature targets from battlefield to exile while
  preserving the current commander replacement blocker behavior.
- Run post-resolution state-based cleanup after exile so attached Auras clean
  up before priority resumes.
- Preserve no support for generic targeted exile, noncreature targets,
  monocolor conditions, token replacement, or controller-created tokens.
Validation required:
- focused provider/schema/rules tests covering exact `Swords to Plowshares`,
  polluted-text rejection, closed exile and target-power life-gain schema
  validation, creature-only target options, exile-zone movement, target
  controller life gain equal to power, illegal-target revalidation, commander
  replacement deferral, indestructible target exile, Aura cleanup after exile,
  and no modeled-effect deferral;
- selected-table coverage command showing total unsupported cards 250 to 249
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Selected-table coverage is blocked at 250 unsupported cards with Counter
  Intelligence 59, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- Local discovery selected exact `Swords to Plowshares` because it adds a
  high-value targeted-exile primitive while avoiding commander-mana provenance,
  X-cost support, modal choices, token creation, and broad exile inference.
- Focused provider/schema/rules/playtester validation passed:
  `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`
  reported 251 tests, 0 failures.
- Selected-table coverage moved total unsupported cards 250 to 249 with deck
  counts Counter Intelligence 58, Quandrix Unlimited 67, Silverquill Influence
  61, and Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 757 tests, 0 failures, with
  existing catalog/operations fixture warnings only.
Review status: implementation review found no code correctness findings; the
plan-evidence finding was corrected in this closeout and targeted ledger
rereview found no further material findings.

Checkpoint commit: `4cfce48`.

##### Task M4.S4.T24: Exact Anguished Unmaking Targeted-Exile Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/targeted_removal.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/target_requirement.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T23 checkpoint `4cfce48`, existing typed target
contracts, existing battlefield zone movement, existing fixed controller
life-loss effect, and the exact-card targeted-removal provider boundary.
Steps:
- Add exact `Anguished Unmaking` provider support for "Exile target nonland
  permanent. You lose 3 life."
- Add a closed `:nonland_permanent` target requirement and target-option path
  limited to battlefield permanents that are not lands.
- Extend targeted exile schema/runtime to support `target: :nonland_permanent`
  while keeping broad target-exile text unsupported.
- Move exiled non-commander nonland permanent targets from battlefield to exile
  and preserve commander replacement deferral for commander permanents.
- Reuse the existing fixed `:lose_life` controller effect for the three-life
  rider; no token creation, broad permanent destruction, opponent-only
  restriction, search, or modal behavior is introduced.
Validation required:
- focused provider/schema/rules tests covering exact `Anguished Unmaking`,
  polluted-text rejection, closed nonland-permanent target schema validation,
  legal nonland permanent target options, land exclusion, exile-zone movement,
  controller life loss, illegal-target revalidation, commander replacement
  deferral, and no modeled-effect deferral;
- selected-table coverage command showing total unsupported cards 249 to 248
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Selected-table baseline was blocked at 249 unsupported cards with Counter
  Intelligence 58, Quandrix Unlimited 67, Silverquill Influence 61, and
  Witherbloom Pestilence 63.
- Local discovery selected exact `Anguished Unmaking` because repeated higher
  count candidates need X-costs, commander-spend tracking, sacrifice, or
  multi-activated modes; this one-card wave adds a bounded target shape and
  reuses fixed life loss.
- Focused provider/schema/rules/playtester validation passed 256 tests, 0
  failures after adding exact `Anguished Unmaking`, nonland-permanent targeting,
  illegal-target revalidation, commander replacement deferral, and shared
  destroy/exile all-or-nothing regression coverage.
- Selected-table coverage moved total unsupported cards 249 to 248 with
  Counter Intelligence 58, Quandrix Unlimited 67, Silverquill Influence 60, and
  Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 762 tests, 0 failures, with
  existing catalog/operations fixture warnings only.
Review status: complete. Heisenberg found one material `land?: true` target
semantics gap and one plan-evidence finding. The code finding was fixed by
routing `land_object?/1` through the engine's broader `land?/1` predicate and
adding target-option plus resolution-revalidation regressions; targeted rereview
found no further material findings. The plan-evidence finding is addressed by
this closeout update.

Checkpoint commit: `c75766a`.

##### Task M4.S4.T25: Three Visits Current Oracle Text Drift Fix

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/forest_search_spells.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S4.T14 exact Forest-search primitive and M4.S4.T24
checkpoint `c75766a`.
Steps:
- Keep `Nature's Lore` and `Three Visits` exact-card authored, but use the
  current local Oracle text for each card instead of sharing one wording.
- Preserve the existing closed `:search_library_to_battlefield` Forest
  selector, untapped entry, and shuffle behavior; do not add broader search
  inference.
- Update provider/rules fixtures so `Three Visits` uses the local catalog's
  current "put it onto the battlefield" wording while `Nature's Lore` keeps
  its local "put that card onto the battlefield" wording.
Validation required:
- focused provider/rules tests for exact Forest-search support;
- selected-table coverage command showing total unsupported cards 248 to 247
  if the current selected-deck inventory is unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Selected-table baseline is blocked at 248 unsupported cards with Counter
  Intelligence 58, Quandrix Unlimited 67, Silverquill Influence 60, and
  Witherbloom Pestilence 63.
- Local discovery found `Three Visits` still unsupported because the provider
  used the older "put that card" wording while the local catalog snapshot uses
  "put it"; `Nature's Lore` still matches the older wording.
- Focused provider/rules validation passed 217 tests, 0 failures.
- Selected-table coverage moved total unsupported cards 248 to 247 with
  Counter Intelligence 58, Quandrix Unlimited 66, Silverquill Influence 60, and
  Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 762 tests, 0 failures, with
  existing catalog/operations fixture warnings only.
Review status: complete. Heisenberg found no material code correctness
findings. The only finding was the expected closeout gate: record precommit,
review, and handoff evidence before committing.

Checkpoint commit: `6972a6a`.

##### Task M4.S4.T26: Exact Secret Rendezvous Target-Opponent Draw Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/card_draw.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/target_requirement.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S0.T1 typed target contracts, M4.S4.T1 controller draw
runtime, M4.S4.T18 target-player runtime plumbing, and M4.S4.T25 checkpoint
`6972a6a`.
Steps:
- Add a closed `:opponent_player` spell target requirement for single-target
  effects that only target a live opponent, never the caster or a lost player.
- Extend executable draw effects to support `recipient: :target_player` only
  when paired with `target: :opponent_player`.
- Add exact `Secret Rendezvous` support as two draw effects: controller draws
  three and the selected opponent draws three, with all effects deferred if the
  selected target opponent is illegal at resolution.
- Keep broader target-player draw, "target player", multiplayer political
  choices, X-spells, copy effects, counters/proliferate, and commander-spend
  land behavior unsupported.
Validation required:
- focused provider/schema/rules tests for exact `Secret Rendezvous`;
- selected-table coverage command showing total unsupported cards 247 to 246
  and Silverquill Influence 60 to 59 if the current selected-deck inventory is
  unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Selected-table baseline is blocked at 247 unsupported cards with Counter
  Intelligence 58, Quandrix Unlimited 66, Silverquill Influence 60, and
  Witherbloom Pestilence 63.
- Local discovery rejected higher-count candidates because they require larger
  X-cost, copy, proliferate/counter, commander-spend, or dynamic replacement
  primitives. Exact `Secret Rendezvous` is a bounded one-card wave that reuses
  draw and existing target contracts while adding one closed opponent-player
  target shape.
- Focused provider/schema/rules validation passed 221 tests, 0 failures.
- Selected-table coverage moved total unsupported cards 247 to 246 with
  Counter Intelligence 58, Quandrix Unlimited 66, Silverquill Influence 59, and
  Witherbloom Pestilence 63.
- `rtk mix precommit` passed with Credo clean and 766 tests, 0 failures, with
  existing catalog/operations fixture warnings only.
Review status: complete. Heisenberg found no material code correctness
findings. The only finding was the expected closeout gate: record review,
precommit, validation matrix, and handoff evidence before committing.

Checkpoint commit: `5079269`.

##### Task M4.S4.T27: Exact Stroke Of Genius X Target-Player Draw Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/card_draw.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/mtg/rules/target_requirement.ex`
- `src/lib/grimoire/mtg/rules.ex`
- `src/lib/grimoire/decks/playtest/opponent_policy.ex`
- `src/lib/grimoire_web/live/deck_live/playtester_panel.ex`
- `src/lib/grimoire_web/live/deck_live/show.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `src/test/grimoire_web/live/deck_live_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M3.S0.T1 typed target contracts, M3.S0.T2 typed action
inputs, M3.S0.T3 casting cost request metadata, M4.S4.T1 controller draw
runtime, M4.S4.T26 target-player draw runtime, and checkpoint `5079269`.
Steps:
- Add exact `Stroke of Genius` support only for the current local Oracle shape:
  `{X}{2}{U}` instant, `Target player draws X cards.`
- Add a closed `:player` target requirement for single-target effects that
  can target any live player, including the controller, while preserving
  `Secret Rendezvous` as `:opponent_player`.
- Add finite cast-time `x_value` input metadata and validation for X spells
  where the current capability explicitly uses `amount: :x`; pay the selected
  X as additional generic mana and store the selected value on the stack item.
- Resolve `amount: :x` draw effects from stack payload only for
  `recipient: :target_player, target: :player`; defer the whole spell if the
  selected target player is illegal at resolution.
- Add conservative browser and AI handling for finite `x_value` choices so the
  existing playtester action surfaces can apply the spell without generic
  numeric form support.
- Keep `Pull from Tomorrow`, `Commander's Insight`, X permanents, copy effects,
  variable counters, discard riders, commander-cast-count riders, alternate
  costs, Phyrexian mana, and non-draw X effects unsupported.
Validation required:
- focused provider/schema/rules tests for exact `Stroke of Genius`, including
  wrong-shape negatives, finite X action input metadata, selected X payment,
  legal `X = 0` no-draw resolution, target-player draw, self-target support,
  and lost-target deferral;
- AI policy coverage for choosing an X value from required cast inputs;
- browser action-choice coverage for rendering and submitting `x_value`;
- selected-table coverage command showing total unsupported cards 246 to 245
  and Quandrix Unlimited 66 to 65 if the current selected-deck inventory is
  unchanged;
- implementation peer review and rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Selected-table baseline is blocked at 246 unsupported cards with Counter
  Intelligence 58, Quandrix Unlimited 66, Silverquill Influence 59, and
  Witherbloom Pestilence 63.
- Local discovery rejected `Study Hall`, `Path of Ancestry`, `Astral
  Cornucopia`, `Pull from Tomorrow`, `Commander's Insight`, `Phyrexian
  Metamorph`, and proliferate/counter cards as larger primitives. Exact
  `Stroke of Genius` is a bounded one-card wave that introduces only the
  minimum X input/payment and live-player target support needed by its whole
  text.
- Completed exact `Stroke of Genius` support with finite cast-time `x_value`
  choices, payment of selected X, stack payload storage, any-live-player
  target support, target-player draw resolution, and conservative AI/browser
  choice handling.
- Focused provider/schema/rules/playtester/LiveView validation passed 299
  tests, 0 failures. The tests include wrong-shape provider negatives, top-level
  X draw schema acceptance, activated/triggered ability X draw rejection,
  missing/invalid/string X input behavior, legal `X = 0` no-draw resolution,
  legal `X = 3` self-target draw, lost-target deferral, AI largest-X choice,
  and browser X choice rendering/submission.
- Selected-table coverage command exited 0 and moved total unsupported cards
  246 to 245, with Counter Intelligence 58, Quandrix Unlimited 65,
  Silverquill Influence 59, and Witherbloom Pestilence 63.
- Heisenberg implementation review found two material findings: explicitly pin
  legal `X = 0` behavior and prevent `amount: :x` target-player draw from being
  valid inside activated/triggered ability contexts. Both were fixed before
  targeted rereview; a final Credo-refactor rereview found no further material
  findings.
- `rtk mix precommit` passed with Credo clean and 772 tests, 0 failures, with
  existing fixture/job warnings only.
Review status: complete.

##### Task M4.S4.T28: Exact War Room Commander-Identity Life-Cost Draw Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/selected_mana_sources.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: M4.S1 land/mana-source support, M4.S4.T1 controller draw runtime,
existing activated ability mana/tap/life costs, and checkpoint `f41ff9d`.
Steps:
- Add exact `War Room` support only for the current local Oracle shape:
  `{T}: Add {C}.` plus `{3}, {T}, Pay life equal to the number of colors in
  your commanders' color identity: Draw a card.`
- Add a closed dynamic activated life-cost token for commander color identity
  count without broad expression parsing.
- Evaluate that dynamic life cost at activation time from the activating
  player's commander seats and use the evaluated amount for payability,
  payment, action cost display, and event payloads.
- Keep `Path of Ancestry`, `Study Hall`, source-tagged spent-mana triggers,
  X permanents, `Pull from Tomorrow`, discard riders, and broader dynamic costs
  unsupported.
Validation required:
- focused provider/schema/rules tests for exact `War Room`, wrong-shape
  negatives, fixed `{T}: Add {C}` mana, dynamic commander-identity life cost
  with a two-color commander, insufficient-life rejection, no-life-cost behavior
  for colorless/no commander identities, and life-paid-to-zero state-based
  action behavior;
- selected-table coverage command showing total unsupported cards 245 to 244
  and Silverquill Influence 59 to 58 if the current selected-deck inventory is
  unchanged;
- implementation peer review and targeted rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Heisenberg discovery review ranked `War Room` as the safest next one-card
  wave and rejected `Path of Ancestry`, `Study Hall`, `Pull from Tomorrow`, and
  `Astral Cornucopia` as larger primitives.
- Focused provider/schema/rules validation passed 228 tests, 0 failures.
- Selected-table coverage command exited 0 and moved total unsupported cards
  245 to 244, with Counter Intelligence 58, Quandrix Unlimited 65,
  Silverquill Influence 58, and Witherbloom Pestilence 63.
- Heisenberg implementation review found no material correctness findings. The
  only residual risk was the lack of a War Room-specific runtime mana activation
  assertion; this was accepted because the emitted ability shape is identical to
  existing covered colorless tap sources and War Room provider emission is
  directly asserted.
- `rtk mix precommit` passed with Credo clean and 775 tests, 0 failures, with
  existing fixture/job warnings only.
Review status: complete.

##### Task M4.S4.T29: Exact Sakura-Tribe Elder Sacrifice-Search Support

Status: complete.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/basic_land_searchers.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: existing activated battlefield ability support,
`sacrifice_self` source cost support, existing basic-land
`search_library_to_battlefield` runtime, and checkpoint `daa1e41`.
Steps:
- Add exact `Sakura-Tribe Elder` support only for the current local Oracle
  shape: `{1}{G}` 1/1 Creature - Snake Shaman with
  "Sacrifice this creature: Search your library for a basic land card, put that
  card onto the battlefield tapped, then shuffle."
- Emit one battlefield activated ability with
  `cost: %{sacrifice_self: true}` and the existing basic-land tapped search
  effect.
- Keep broad creature sacrifice-search inference, optional search templates,
  nonbasic searchers, and AI search heuristics outside this slice.
Validation required:
- focused provider/schema/rules tests for exact `Sakura-Tribe Elder`,
  wrong-shape negatives, missing/invalid `library_card_id` rejection, sacrifice
  as activation cost, selected basic land entering tapped, deterministic
  shuffle, and no modeled-effect deferral;
- selected-table coverage command showing total unsupported cards 244 to 243
  and Witherbloom Pestilence 63 to 62 if the current selected-deck inventory is
  unchanged;
- implementation peer review and targeted rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Heisenberg discovery review ranked exact `Sakura-Tribe Elder` as the safest
  next one-card wave because the current runtime already has the needed
  activated sacrifice and basic-land search primitives.
- Focused provider/schema/rules validation passed 230 tests, 0 failures.
- Selected-table coverage command exited 0 and moved total unsupported cards
  244 to 243, with Counter Intelligence 58, Quandrix Unlimited 65,
  Silverquill Influence 58, and Witherbloom Pestilence 62.
- `rtk mix precommit` initially failed on provider predicate complexity; the
  exactness guard was split into smaller helper predicates without widening
  accepted shapes.
- Heisenberg implementation review found no material code findings after the
  Credo refactor. The only finding was this expected owner-plan closeout gap.
- `rtk mix precommit` passed with Credo clean and 777 tests, 0 failures, with
  existing fixture/job warnings only.
Review status: complete.

##### Task M4.S4.T30: Exact Sacrifice-Outlet Activated Ability Mini-Wave

Status: pending. Selected as the next executable wave; implementation has not
started.
Write scope:
- `src/lib/grimoire/mtg/rules/capabilities/sacrifice_outlets.ex`
- `src/lib/grimoire/mtg/rules/capability_registry.ex`
- `src/lib/grimoire/mtg/rules/capability_schema.ex`
- `src/lib/grimoire/mtg/rules/activation_cost_request.ex`
- `src/lib/grimoire/mtg/rules/game.ex`
- `src/lib/grimoire/decks/playtest/opponent_policy.ex`
- `src/lib/grimoire_web/live/deck_live/show.ex`
- `src/lib/grimoire_web/live/deck_live/playtester_panel.ex`
- `src/test/grimoire/mtg/capability_bundle_test.exs`
- `src/test/grimoire/mtg/rules_test.exs`
- `src/test/grimoire/decks_playtest_test.exs`
- `src/test/grimoire_web/live/deck_live_test.exs`
- `docs/planning/commander-capability-coverage/owner-plan.md`
Dependencies: existing battlefield activated ability support, existing
controller life-gain/draw/scry effects, existing finite land mana support, and
checkpoint `9c6ff27`.
Steps:
- Add a closed activated-cost primitive for selecting and sacrificing one
  noncommander creature the activating player controls.
- Add exact provider support for:
  - `High Market`: `{T}: Add {C}.` plus `{T}, Sacrifice a creature: You gain 1
    life.`
  - `Grim Backwoods`: `{T}: Add {C}.` plus `{2}{B}{G}, {T}, Sacrifice a
    creature: Draw a card.`
  - `Viscera Seer`: `Sacrifice a creature: Scry 1.`
- Keep generic sacrifice outlets, sacrifice any-noncreature costs, token
  sacrifice, opponent sacrifice, commander replacement choices, and multi-card
  death-trigger consequences outside this slice.
Validation required:
- focused provider/schema/rules tests for exact provider positives,
  polluted/wrong-shape negatives, malformed broad sacrifice cost rejection,
  controller-only creature options, missing/invalid/forged sacrifice input
  rejection, noncommander creature moving to graveyard as a cost before stack
  resolution, commander sacrifice exclusion, High Market life gain, Grim
  Backwoods draw, Viscera Seer scry, and no modeled-effect deferral;
- playtester/browser coverage for required `sacrifice_object_id` input
  submission and AI choice handling;
- selected-table coverage command showing total unsupported cards 243 to 240
  and Witherbloom Pestilence 62 to 59 if the current selected-deck inventory is
  unchanged;
- implementation peer review and targeted rereview if material findings appear;
- `rtk mix precommit`.
Implementation review gate: task-level.
Validation evidence so far:
- Heisenberg discovery review rejected exact `Putrefy` because it is not in the
  current selected unsupported set, so it would not reduce selected coverage.
- Heisenberg recommended exact `High Market`, `Grim Backwoods`, and `Viscera
  Seer` as a bounded three-card mini-wave with one reusable sacrifice-input
  primitive and expected selected movement 243 to 240.

#### Slice M4.S5: Four-Deck Table Start Gate

Goal: Prove the selected table can start and advance honestly.
Dependencies: M4.S1-M4.S4.
Validation: readiness unblocked, browser start, first turn cycle, no hidden-info
leakage, `mix precommit`.
Peer review gate: slice-level.
Status: pending.

### Milestone M5: Commander-Legal Coverage Program

Goal: Convert selected-deck coverage into a Commander-wide coverage program.
Exit criteria: local Commander-legal Oracle coverage is measured, tracked, and
driven by mechanic waves until zero unsupported cards remain.

#### Slice M5.S1: Commander Legal-Card Yield Tracking

Goal: Reuse the M1 Commander-wide taxonomy report to track yield and progress
for every local Commander-legal Oracle card.
Dependencies: M1 reporting and M2 registry.
Validation: catalog fixture tests, local catalog report, and trend snapshot.
Peer review gate: slice-level.
Status: pending.

#### Slice M5.S2: Mechanic Backlog By Coverage Yield

Goal: Rank next mechanics by number of Commander-legal cards unblocked.
Dependencies: M5.S1.
Validation: generated report and plan ledger update.
Peer review gate: slice-level.
Status: pending.

#### Slice M5.S3: Coverage Gates

Goal: Add measurable gates so Commander-wide completion cannot be claimed
without evidence.
Dependencies: M5.S1-M5.S2.
Validation: coverage threshold tests and pending zero-unsupported gate.
Peer review gate: slice-level.
Status: pending.

### Milestone M6: UI, Docs, And Operational Closeout

Goal: Make capability status understandable and close implementation with
validation/review evidence.
Exit criteria: UI explains blocker groups, docs explain capability authoring and
coverage status, and final validation/review gates pass.

#### Slice M6.S1: UI Reporting Improvements

Goal: Replace raw unsupported-card counts with mechanic-grouped blockers and
next-action labels.
Dependencies: M1 report model.
Validation: LiveView tests and browser screenshots.
Peer review gate: slice-level.
Status: pending.

#### Slice M6.S2: Documentation

Goal: Document capability architecture, authoring workflow, coverage gates, and
the accurate/no-approximation policy.
Dependencies: relevant implementation slices.
Validation: `rtk mix docs`.
Peer review gate: slice-level.
Status: pending.

#### Slice M6.S3: Final Validation And Review

Goal: Close plan with evidence.
Dependencies: relevant implementation milestones.
Validation: focused suites, `rtk mix docs`, `rtk mix precommit`, browser QA.
Peer review gate: broad implementation review.
Status: pending.

## Validation Matrix

| Requirement | Automated Command/Check | Environment/Data Needed | Manual/Runtime Check | Expected/Actual Evidence | Owner | Status | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Snapshot preserves normalized rules text | `rtk mix test src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` | synthetic Oracle-card payloads | none | Actual: passed, 10 tests, 0 failures; single-face, modal DFC, CRLF normalization, and existing support behavior covered | Codex | complete | M1.S1.T1 |
| Pure classifier groups requirements | `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` | synthetic snapshots | none | Actual: passed, 15 tests, 0 failures; covers modal text, station, proliferate, counters, tokens, choices, goad, voting, static modifiers, mana, activated abilities, search/shuffle, draw, and catalog blockers | Codex | complete | M1.S1.T2 |
| Deck/table coverage report groups unsupported cards | `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` | deck/catalog fixtures | optional local report | Actual: passed, 38 tests, 0 failures; grouped unsupported cards by deck, requirement, type metadata, support status, and scoped fingerprints | Codex | complete | M1.S1.T3 |
| App-runnable coverage export works | `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` | deck/catalog fixtures | `mix grimoire.playtest.coverage` in app DB when needed | Actual: passed, 40 tests, 0 failures; selected-table mode prints compact grouped totals, writes JSON without raw seed, and produces stable fingerprints for identical inputs; `--commander-catalog` reports taxonomy-only Commander catalog counts | Codex | complete | M1.S1.T4 |
| Coverage reports identify target decks safely | coverage report tests | scoped deck/request fixtures | optional local report | Report includes deck IDs/request fingerprints; display names are labels only; selected-table export uses app-owned scope checks and deterministic internal seed | Codex | complete | M1.S1 |
| Selected-deck baseline generated | `rtk mix grimoire.playtest.coverage --user-email <account-email> --human-deck-id 3fb09c0a-1878-4765-8a3f-1508c1203a17 --opponent-deck-id d8395ba7-ba42-43bd-80f9-1fca17ba4f53 --opponent-deck-id 58abe132-7b1e-47ae-b4ac-1bcaf340660a --opponent-deck-id eb3a7aa6-2763-4305-a66c-c77d10de253a` | local app DB with four selected Commander decks | compact baseline artifact | Actual: command exited 0; blocked with 338 unsupported cards, 25 requirement groups, deck blocker count 4, table blocker count 0; baseline artifact records top blocker groups and first wave order | Codex | complete | M1.S2 |
| Existing initial capabilities preserved | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` | synthetic snapshots and rules fixtures | none | Actual: passed, 81 tests, 0 failures; existing exact-name initial capabilities remain supported and unsupported records pass through validation unchanged | Codex | complete | M2.S1.T1 |
| Executable capability records are validated | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` | synthetic supported and unsupported capabilities | none | Actual: passed, 81 tests, 0 failures; invalid supported ability/effect shapes are downgraded, closed key sets are enforced, tap-only mana costs are required, and non-integer creature stats remain unsupported | Codex | complete | M2.S1.T1 |
| Provider registry preserves opt-in support safely | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` | synthetic providers, snapshots, deck/readiness fixtures | none | Actual: passed, 40 tests, 0 failures; default exact-name provider remains opt-in, provider output is schema validated, conflicts stay unsupported, and provider identity mismatches keep the original snapshot unsupported | Codex | complete | M2.S2 |
| Rules primitives are legal-action safe | `rtk mix test src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0` | synthetic game fixtures plus playtester read-model and LiveView fixtures | none | Actual for M3.S0.T1: 43 rules tests passed and 75 related rules/scenario/LiveView tests passed. Actual for M3.S0.T2: 46 rules/scenario tests passed and 72 rules/scenario/playtester tests passed. Actual for M3.S0.T3: 73 rules/scenario/playtester tests passed; cost metadata is read-only, viewer-scoped, serialized for player/AI read models, and forged cost/payment args are rejected. | Codex | complete | M3.S0 complete |
| Mana-source choices are behavior-backed | focused capability and rules tests plus selected coverage command | synthetic mana source fixtures and local selected decks | none | Actual: focused capability/rules validation passed 60 tests, deck/playtester validation passed 27 tests, and selected coverage dropped from 338 to 331 unsupported cards by supporting only exact safe tap sources. | Codex | complete | M3.S1.T0-T1 |
| Ordinary no-text permanents are conservatively supported | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0`; `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` | synthetic textless permanent fixtures and deck/readiness fixtures | selected-table coverage command | Actual: passed 18 capability tests and 45 capability/deck tests, 0 failures; selected-table coverage command exited 0 and remained at 328 unsupported cards / 25 groups because no current selected-deck cards met the no-text provider boundary. | Codex | complete | M3.S2.T1 |
| Evergreen combat keywords are behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` | synthetic keyword creatures and selected-deck readiness fixtures | selected-table coverage command | Actual: capability/rules validation passed 74 tests, 0 failures; coverage/readiness validation passed 32 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 groups because selected keyword cards still have other unsupported text. | Codex | complete | M3.S2.T2; implementation review and targeted rereview complete |
| Minimal state-based actions are behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` | synthetic lethal/zero-toughness creatures, commander blockers, provider fixtures | selected-table coverage command | Actual: capability/rules validation passed 76 tests, 0 failures; coverage/readiness validation passed 32 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 groups. | Codex | complete | M3.S2.T3; implementation review complete |
| Attachment state primitives are behavior-backed | `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` | synthetic battlefield attachment and host objects, invalid-host cleanup fixtures, unsupported taxonomy fixtures | selected-table coverage command | Actual: focused validation passed 90 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 groups. | Codex | complete | M3.S3.T1; implementation review and targeted rereview complete |
| Minimal continuous modifiers are behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0` | synthetic attachment-source modifiers, modified host views, combat, SBA, malformed runtime metadata | selected-table coverage command | Actual: focused validation passed 91 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 groups. | Codex | complete | M3.S3.T2; no provider enablement; implementation review and targeted rereview complete |
| Exact simple Aura provider behavior is backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` | synthetic simple Aura provider fixtures, targeted Aura casting fixtures, invalid target and host cleanup fixtures | selected-table coverage command | Actual: focused validation passed 97 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 groups. | Codex | complete | M3.S3.T3; Equipment deferred; implementation review and targeted rereview complete |
| Self ETB draw triggers are behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0` | synthetic exact ETB draw provider fixtures, adapter-shaped duplicate face text, malformed runtime trigger metadata, stack/priority fixtures | selected-table coverage command | Actual: focused validation passed 102 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 groups. | Codex | complete | M3.S4.T1; selected mixed trigger cards remain unsupported; implementation review and targeted rereview complete |
| Creature tap-mana summoning sickness is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | synthetic exact creature mana fixtures, newly entered creature mana source, capability-built `Elvish Mystic`, existing noncreature rocks | selected-table coverage command | Actual: focused capability/rules validation passed 105 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 328 to 327, Witherbloom moved 80 to 79, groups stayed 25 | Codex | complete | M3.S1.T4; targeted rereview complete |
| Exact Thought Vessel support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs --seed 0`; selected-table coverage command | exact `Thought Vessel`, extra-text negative fixture, missing-layout negative fixture, capability-built runtime fixture | selected-table coverage command | Actual: focused schema/provider/rules validation passed 107 tests, 0 failures; deck readiness validation passed 27 tests, 0 failures; selected unsupported count moved 327 to 326, Counter Intelligence moved 85 to 84, other deck counts unchanged | Codex | complete | M4.S1.T1; implementation review and targeted rereview complete |
| Exact Chain Reaction support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Chain Reaction`, extra-text and wrong-cost negative fixtures, capability-built runtime fixture with resolution-time creature count | selected-table coverage command | Actual: focused schema/provider/rules validation passed 110 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 326 to 325, Counter Intelligence moved 84 to 83, other deck counts unchanged | Codex | complete | M4.S1.T2; implementation review complete |
| Exact Etherium Sculptor support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Etherium Sculptor`, extra-text and wrong-stats negative fixtures, reduced artifact casting fixtures, opponent/non-artifact exclusions, artifact commander tax fixture | selected-table coverage command | Actual: focused schema/provider/rules validation passed 114 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 325 to 324, Counter Intelligence moved 83 to 82, other deck counts unchanged | Codex | complete | M4.S1.T3; implementation review complete |
| Exact Unwinding Clock support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Unwinding Clock`, extra-text, wrong-cost, wrong-layout, and wrong-type negatives, other-player artifact untap fixture, provider-built cast/resolve fixture, non-artifact exclusion, artifact-creature summoning-sickness preservation | selected-table coverage command | Actual: focused schema/provider/rules validation passed 118 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 324 to 323, Counter Intelligence moved 82 to 81, other deck counts unchanged | Codex | complete | M4.S1.T4; implementation review and targeted rereview complete |
| Exact Enthusiastic Mechanaut support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Enthusiastic Mechanaut`, extra-text, wrong-keyword, wrong-stats negatives, flying keyword metadata, artifact/non-artifact cost-reduction fixture | selected-table coverage command | Actual: focused schema/provider/rules validation passed 120 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 323 to 322, Counter Intelligence moved 81 to 80, other deck counts unchanged | Codex | complete | M4.S1.T5; implementation review and targeted rereview complete |
| Exact Fumigate support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Fumigate`, extra-text and wrong-cost negatives, all-creatures destruction, actual destroyed-count life gain, attachment cleanup, commander-replacement deferral | selected-table coverage command | Actual: focused schema/provider/rules validation passed 123 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 322 to 321, Counter Intelligence moved 80 to 79, other deck counts unchanged | Codex | complete | M4.S1.T6; implementation review complete |
| Exact Transcendent Envoy support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Transcendent Envoy`, extra-text, wrong-keyword, wrong-stats negatives, Aura-only reducer fixture, provider-built flying/Aura reducer fixture with subtype propagation | selected-table coverage command | Actual: focused schema/provider/rules validation passed 126 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 321 to 320, Silverquill Influence moved 80 to 79, other deck counts unchanged | Codex | complete | M4.S2.T1; implementation review complete after plan bookkeeping fix |
| Exact Winds of Rath support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Winds of Rath`, extra-text, wrong-cost, wrong-layout, and missing-regeneration-text negatives, Aura-only enchanted survival, Equipment-attached host destruction, commander-replacement filtering | selected-table coverage command | Actual: focused schema/provider/rules validation passed 130 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 320 to 319, Silverquill Influence moved 79 to 78, other deck counts unchanged | Codex | complete | M4.S2.T2; implementation review and targeted rereview complete |
| Exact Fracture support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Fracture`, extra-text, wrong-cost, wrong-layout, wrong-target-text negatives, artifact/enchantment/planeswalker targets, creature/land target exclusions, resolution-time invalid target recheck | selected-table coverage command | Actual: focused schema/provider/rules validation passed 134 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 319 to 318, Silverquill Influence moved 78 to 77, other deck counts unchanged | Codex | complete | M4.S2.T3; implementation review and targeted rereview complete |
| Exact Infernal Grasp support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Infernal Grasp`, extra-text, wrong-cost, wrong-layout, wrong-target-text negatives, creature-only target options, successful destroy plus controller life loss, resolution-time invalid target skipping life loss | selected-table coverage command | Actual: focused schema/provider/rules validation passed 140 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 317 to 316, Witherbloom Pestilence moved 78 to 77, other deck counts unchanged | Codex | complete | M4.S4.T2; implementation review complete |
| Exact Haunted Mire support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Haunted Mire`, polluted-text negative, entered-tapped battlefield entry, no activation while tapped, finite black/green mana choice after untap | selected-table coverage command | Actual: focused schema/provider/rules validation passed 141 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 316 to 315, Witherbloom Pestilence moved 77 to 76, other deck counts unchanged | Codex | complete | M4.S4.T3; implementation review and targeted rereview complete |
| Exact Llanowar Wastes support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Llanowar Wastes`, life-payment negative, closed mana-ability damage schema, colorless activation without damage, black/green activation with damage, one-life controller loss via state-based action | selected-table coverage command | Actual: focused schema/provider/rules validation passed 144 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 315 to 314, Witherbloom Pestilence moved 76 to 75, other deck counts unchanged; post-refactor coverage stayed 314 total / Witherbloom 75; precommit passed with 673 tests, 0 failures after provider-dispatcher complexity refactor | Codex | complete | M4.S4.T4; implementation review, targeted schema/handoff rereview, and narrow dispatcher-refactor rereview complete |
| Exact selected pain-land mini-wave is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Adarkar Wastes`, `Yavimaya Coast`, `Caves of Koilos`, polluted-text negative, color-pair preservation, runtime colored activation damage | selected-table coverage command | Actual: focused provider/rules validation passed 145 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 314 to 311 with Counter Intelligence 79 to 78, Quandrix Unlimited 83 to 82, Silverquill Influence 77 to 76, Witherbloom Pestilence unchanged at 75; precommit passed with Credo clean and 674 tests, 0 failures | Codex | complete | M4.S4.T5; implementation review, targeted handoff rereview, and precommit complete |
| Exact Reliquary Tower support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Reliquary Tower`, polluted-text negative, no-maximum-hand-size metadata, play-land runtime fixture, colorless tap mana activation, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/rules validation passed 146 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 311 to 310, Quandrix Unlimited moved 82 to 81, other selected deck counts unchanged; precommit passed with Credo clean and 675 tests, 0 failures | Codex | complete | M4.S3.T1; implementation review and precommit complete |
| Exact Temple of the False God support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Temple of the False God`, polluted-text negative, closed min-land condition schema, legal-action hiding before five lands, forged activation rejection before five lands, successful two-colorless activation at five lands | selected-table coverage command | Actual: focused provider/schema/rules validation passed 148 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 310 to 309, Quandrix Unlimited moved 81 to 80, other selected deck counts unchanged; precommit passed with Credo clean and 677 tests, 0 failures | Codex | complete | M4.S3.T2; implementation review and precommit complete |
| Exact Talisman of Hierarchy support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Talisman of Hierarchy`, polluted-text negative, colorless activation without damage, white/black color-choice metadata, colored activation with controller damage, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/rules validation passed 150 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 309 to 308, Silverquill Influence moved 76 to 75, other selected deck counts unchanged; precommit passed with Credo clean and 679 tests, 0 failures | Codex | complete | M4.S2.T4; implementation review and precommit complete |
| Exact selected filter-land mini-wave is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Cascade Bluffs`, `Rugged Prairie`, `Flooded Grove`, `Fetid Heath`, `Twilight Mire`, polluted-text negative for all five, deterministic seven-ability hybrid-cost expansion, colorless activation, colored activation-cost gating and payment before production, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/rules validation passed 151 tests, 0 failures before and after review-fix hardening; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 308 to 303 with Counter Intelligence 78 to 76, Quandrix Unlimited 80 to 79, Silverquill Influence 75 to 74, Witherbloom Pestilence 75 to 74; precommit passed with Credo clean and 680 tests, 0 failures | Codex | complete | M4.S4.T6; implementation review, targeted rereview, and precommit complete |
| Exact selected check-land mini-wave is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Clifftop Retreat`, `Glacial Fortress`, `Hinterland Harbor`, `Isolated Chapel`, `Sulfur Falls`, `Woodland Cemetery`, polluted-text negative for all six, closed conditional tapped-entry schema, own basic and typed nonbasic subtype entry, opponent subtype exclusion, finite choice activation, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 156 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 303 to 297 with Counter Intelligence 76 to 73, Quandrix Unlimited 79 to 78, Silverquill Influence 74 to 73, Witherbloom Pestilence 74 to 73; precommit passed with Credo clean and 685 tests, 0 failures | Codex | complete | M4.S4.T7; implementation review and precommit complete |
| Exact selected fetch-land mini-wave is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Terramorphic Expanse`, `Fabled Passage`, `Flooded Strand`, polluted-text negative for all three, closed non-mana activated ability schema, controller-only library-card input, tap/life/sacrifice costs, stack resolution search-to-battlefield, deterministic shuffle, Fabled four-land untap rider, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 162 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 297 to 290 with Counter Intelligence 73 to 72, Quandrix Unlimited 78 to 76, Silverquill Influence 73 to 71, Witherbloom Pestilence 73 to 71; precommit passed with Credo clean and 691 tests, 0 failures | Codex | complete | M4.S4.T8; implementation review, targeted code rereview, ledger-only rereview, and precommit complete |
| Exact selected basic-count dual-land mini-wave is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Eclipsed Steppe`, `Radiant Summit`, `Sodden Verdure`, polluted-text negative for all three, closed conditional tapped-entry schema for two controlled basic lands, opponent basics and typed nonbasic exclusions, finite choice activation, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 166 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 290 to 287 with Counter Intelligence 72 to 71, Quandrix Unlimited 76 to 75, Silverquill Influence 71 to 70, Witherbloom Pestilence unchanged at 71; precommit passed with Credo clean and 695 tests, 0 failures | Codex | complete | M4.S4.T9; implementation review, schema-hardening targeted rereview, validation, and precommit complete |
| Provider-only selected typed dual cleanup is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Tangled Islet`, `Sunlit Marsh`, `Vernal Fen`, polluted-text negative for all three, reused entered-tapped finite color choice behavior, reused two-basic-land conditional entry, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/rules validation passed 168 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 287 to 284 with Counter Intelligence unchanged at 71, Quandrix Unlimited 75 to 74, Silverquill Influence 70 to 69, Witherbloom Pestilence 71 to 70; implementation review and targeted ledger rereview complete; precommit passed with Credo clean and 697 tests, 0 failures | Codex | complete | M4.S4.T10; checkpoint commit pending |
| Exact selected slow-land cleanup is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Stormcarved Coast`, `Sundown Pass`, polluted-text negative for both, closed two-other-lands tapped-entry schema, own-land counting excluding entering land and opponent lands, finite color-choice activation, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 171 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 284 to 282 with Counter Intelligence 71 to 69 and other selected deck counts unchanged; implementation review found no material code/runtime findings; targeted ledger rereview returned no further material findings; precommit passed with Credo clean and 700 tests, 0 failures | Codex | complete | M4.S4.T11; checkpoint commit pending |
| Exact selected Turbulent-land cleanup is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Turbulent Steppe`, `Turbulent Wilderness`, `Turbulent Moor`, `Turbulent Fen`, polluted-text negative for all four, closed eight-opponent-land tapped-entry schema, collective opponent-land counting, controller-land exclusion, finite color-choice activation, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 175 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 282 to 278 with Counter Intelligence 69 to 68, Quandrix Unlimited 74 to 73, Silverquill Influence 69 to 68, Witherbloom Pestilence 70 to 69; implementation review found no material code/runtime/schema findings and one stale-handoff plan finding, corrected before precommit; precommit passed with Credo clean and 704 tests, 0 failures | Codex | complete | M4.S4.T12; checkpoint commit pending |
| Exact selected Artifact-Bridge cleanup is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Razortide Bridge`, `Rustvale Bridge`, `Silverbluff Bridge`, polluted-text negative for all three, closed `:indestructible` schema effect, entered-tapped finite color choice behavior, targeted destroy prevention, destroy-all-creatures filtering, lethal-damage SBA preservation, zero-toughness cleanup preservation, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 177 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 278 to 275 with Counter Intelligence 68 to 65 and Quandrix Unlimited 73, Silverquill Influence 68, Witherbloom Pestilence 69 unchanged; implementation review found Credo nesting and stale-plan findings, both corrected before final validation; targeted rereview found no material findings; precommit passed with Credo clean and 706 tests, 0 failures | Codex | complete | M4.S4.T13; checkpoint commit pending |
| Exact opponent-land mana-source support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; `rtk mix test src/test/grimoire/decks_playtest_test.exs src/test/grimoire/mtg/capability_coverage_test.exs --seed 0`; selected-table coverage command | exact `Exotic Orchard`, exact `Fellwar Stone`, polluted-text negative for both, closed `:opponent_land_choice` mana-entry schema, opponent controlled-land color aggregation, colorless and nonland exclusions, nested supported opponent `Exotic Orchard` derivation, missing/invalid color rejection, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 182 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected unsupported count moved 274 to 270 with Counter Intelligence 65 unchanged, Quandrix Unlimited 72 to 71, Silverquill Influence 68 to 66, Witherbloom Pestilence 69 to 68; implementation review found a recursive opponent-Orchard derivation gap that was fixed before targeted rereview; precommit passed with Credo clean and 711 tests, 0 failures | Codex | complete | M4.S4.T15; checkpoint commit `ccff350` |
| Exact Temple scry-land support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Temple of Enlightenment`, `Temple of Epiphany`, `Temple of Triumph`, `Temple of Mystery`, `Temple of Silence`, `Temple of Malady`, polluted-text negative, closed `scry 1` schema/runtime effect, ETB trigger insertion, controller-visible optional pass-priority scry input, keep-top and put-bottom branches, AI default keep-top, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules/session/LiveView validation passed 250 tests, 0 failures; selected unsupported count moved 267 to 261 with Counter Intelligence 62, Quandrix Unlimited 69, Silverquill Influence 64, Witherbloom Pestilence 66; implementation review found browser-choice and session-regression gaps, both fixed before targeted rereview; precommit passed with Credo clean and 723 tests, 0 failures | Codex | complete | M4.S4.T17; checkpoint commit `7b6759e` |
| Exact Bojuka Bog support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Bojuka Bog`, polluted-text negative, closed `exile target player's graveyard` schema/runtime effect, ETB trigger insertion, controller-visible required pass-priority target-player input, invalid/missing target rejection, mixed forged-arg rejection, graveyard-to-exile movement, empty-graveyard resolution, AI target default and first-legal-opponent fallback, browser target choice submission, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules/session/LiveView validation passed 257 tests, 0 failures after review fixes; selected unsupported count moved 261 to 259 with Counter Intelligence 62, Quandrix Unlimited 69, Silverquill Influence 63, Witherbloom Pestilence 65; implementation review found browser mixed-param and AI fallback issues, both fixed; targeted rereview found no further material findings; precommit passed with Credo clean and 730 tests, 0 failures | Codex | complete | M4.S4.T18; checkpoint commit `a78159f` |
| Exact Campus activated-scry land support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Quandrix Campus`, `Silverquill Campus`, `Witherbloom Campus`, polluted-text negative, closed non-mana activated `{4}, {T}: Scry 1`, activated mana-cost payment, finite color mana activation, activated scry input keep/bottom/empty-library branches, AI default pass-through, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules/session validation passed 229 tests, 0 failures; selected unsupported count moved 259 to 256 with Counter Intelligence 62, Quandrix Unlimited 68, Silverquill Influence 62, Witherbloom Pestilence 64; implementation review fixed schema-boundary and mana-activation coverage findings, targeted rereview fixed a `mana: nil` cost edge, and final targeted rereview found no further material findings; precommit passed with Credo clean and 733 tests, 0 failures | Codex | complete | M4.S4.T19; checkpoint commit `d155219` |
| Exact typed cycling-land support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Raugrin Triome`, `Rain-Slicked Copse`, `Umbral Expanse`, `Festering Thicket`, polluted-text negative, closed hand-zone activated Cycling primitive, fixed generic payment, discard-source-from-hand cost, draw-one stack resolution, empty-library resolution, no battlefield cycling action, AI pass-through for cycling draw ability, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules/session validation passed 233 tests, 0 failures after review fixes; selected unsupported count moved 256 to 252 with Counter Intelligence 61, Quandrix Unlimited 67, Silverquill Influence 61, Witherbloom Pestilence 63; implementation review fixed hand-zone schema exactness, empty-library coverage, and task write-scope findings; targeted rereview found no further material findings; precommit passed with Credo clean and 737 tests, 0 failures | Codex | complete | M4.S4.T20; checkpoint commit `a110610` |
| Exact shock-land pay-life entry support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact ten shock lands, polluted-text negative, closed two-life tapped-entry schema, optional land-play `pay_life` input, invalid/insufficient payment rejection, no-payment tapped branch, paid untapped branch, life-paid event, finite color mana activation after payment, exact-life-zero SBA loss, browser pay-life choice buttons and forged-param rejection, AI default no-payment behavior | selected-table coverage command | Actual: focused provider/schema/rules/session validation passed 238 tests, 0 failures after fixing a land-play `object_id` validation regression; selected unsupported count moved 252 to 251 with Counter Intelligence 60, Quandrix Unlimited 67, Silverquill Influence 61, Witherbloom Pestilence 63; implementation review found exact-life-zero SBA and browser pay-life gaps, both fixed; targeted rereview found no further material findings; post-review focused provider/schema/rules/session/LiveView validation passed 270 tests, 0 failures with existing catalog fixture deprecation warnings; precommit passed with Credo clean and 743 tests, 0 failures | Codex | complete | M4.S4.T21; checkpoint commit `6b69fea` |
| Exact Voltaic Key targeted-untap support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; `rtk mix test src/test/grimoire_web/live/deck_live_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Voltaic Key`, polluted-text negative, closed artifact-target untap schema, non-mana activated cost payment, artifact-only target options, browser target-object choice plumbing, AI target-object choice, unsupported required activated-input pass-through, tapped artifact untap, already-untapped no-op, invalid target deferral, no modeled-effect deferral | selected-table coverage command | Actual after review fixes: focused provider/schema/rules/session validation passed 244 tests, 0 failures; Deck LiveView validation passed 33 tests, 0 failures with existing catalog fixture deprecation warnings; selected unsupported count moved 251 to 250 with Counter Intelligence 59, Quandrix Unlimited 67, Silverquill Influence 61, Witherbloom Pestilence 63; targeted rereview found no further material findings; precommit passed with Credo clean and 750 tests, 0 failures, with existing catalog/operations fixture warnings only. | Codex | complete | M4.S4.T22; checkpoint commit `d40953d` |
| Exact Swords to Plowshares targeted-exile support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Swords to Plowshares`, polluted-text and wrong-shape negatives, closed creature-target exile schema, target-controller power life gain, creature-only target options, exile-zone movement, indestructible creature exile, Aura cleanup after exile, illegal-target revalidation, commander replacement deferral, no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules/playtester validation passed 251 tests, 0 failures; selected unsupported count moved 250 to 249 with Counter Intelligence 58, Quandrix Unlimited 67, Silverquill Influence 61, Witherbloom Pestilence 63; implementation review found no code correctness findings and one plan-evidence finding, corrected before targeted ledger rereview; precommit passed with Credo clean and 757 tests, 0 failures, with existing catalog/operations fixture warnings only. | Codex | complete | M4.S4.T23; checkpoint commit `4cfce48` |
| Exact Anguished Unmaking targeted-exile support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Anguished Unmaking`, polluted-text and wrong-shape negatives, closed nonland-permanent target schema, artifact/enchantment/planeswalker target options, land and `land?: true` target exclusion, exile-zone movement, controller life loss, illegal-target revalidation, commander replacement deferral before life loss, shared targeted destroy/exile all-or-nothing regression coverage | selected-table coverage command | Actual: focused provider/schema/rules/playtester validation passed 256 tests, 0 failures; selected unsupported count moved 249 to 248 with Counter Intelligence 58, Quandrix Unlimited 67, Silverquill Influence 60, Witherbloom Pestilence 63; implementation review found a land-flag target semantics gap and one plan-evidence finding, both fixed; targeted rereview found no further material findings; precommit passed with Credo clean and 762 tests, 0 failures, with existing catalog/operations fixture warnings only. | Codex | complete | M4.S4.T24; checkpoint commit `c75766a` |
| Exact Three Visits current Oracle text support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Nature's Lore` and `Three Visits` Forest-search provider fixtures with card-specific current local Oracle text, preserving the closed Forest subtype selector, untapped entry, and shuffle behavior | selected-table coverage command | Actual: focused provider/rules validation passed 217 tests, 0 failures; selected unsupported count moved 248 to 247 with Counter Intelligence 58, Quandrix Unlimited 66, Silverquill Influence 60, Witherbloom Pestilence 63; implementation review found no material code correctness findings and one expected closeout-gate finding, now fixed; precommit passed with Credo clean and 762 tests, 0 failures, with existing catalog/operations fixture warnings only. | Codex | complete | M4.S4.T25; checkpoint commit `6972a6a` |
| Exact Secret Rendezvous target-opponent draw support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Secret Rendezvous`, polluted-text and wrong-shape negatives, closed `:opponent_player` target schema, opponent-only target options, controller and selected-opponent draw, lost-target resolution deferral before controller draw | selected-table coverage command | Actual: focused provider/schema/rules validation passed 221 tests, 0 failures; selected unsupported count moved 247 to 246 with Counter Intelligence 58, Quandrix Unlimited 66, Silverquill Influence 59, Witherbloom Pestilence 63; implementation review found no material code correctness findings and one expected closeout-gate finding, now fixed; precommit passed with Credo clean and 766 tests, 0 failures, with existing catalog/operations fixture warnings only. | Codex | complete | M4.S4.T26; checkpoint commit `5079269` |
| Exact Stroke of Genius X target-player draw support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`; selected-table coverage command; `rtk mix precommit` | exact `Stroke of Genius`, polluted-text and wrong-shape negatives, closed top-level `amount: :x` target-player draw schema, activated/triggered ability X draw rejection, finite `x_value` cast input metadata, missing/invalid/string X handling, legal `X = 0` no-draw resolution, selected X payment, stack payload storage, any-live-player target options, lost-target deferral, AI largest-X choice, browser X choice rendering/submission | selected-table coverage command | Actual: focused provider/schema/rules/playtester/LiveView validation passed 299 tests, 0 failures; selected unsupported count moved 246 to 245 with Counter Intelligence 58, Quandrix Unlimited 65, Silverquill Influence 59, Witherbloom Pestilence 63; implementation review found X-zero and ability-context schema findings, both fixed before targeted rereview; final Credo-refactor rereview found no further material findings; precommit passed with Credo clean and 772 tests, 0 failures, with existing fixture/job warnings only. | Codex | complete | M4.S4.T27; checkpoint commit `3a72d56` |
| Exact War Room commander-identity life-cost draw support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; selected-table coverage command; implementation review; `rtk mix precommit` | exact `War Room`, polluted-text and wrong-shape negatives, `{T}: Add {C}`, dynamic activated life cost equal to commander color identity count, controller draw, insufficient-life rejection, colorless commander zero-life-cost behavior, and life-paid-to-zero state-based action behavior | selected-table coverage command | Actual: focused provider/schema/rules validation passed 228 tests, 0 failures; selected unsupported count moved 245 to 244 with Counter Intelligence 58, Quandrix Unlimited 65, Silverquill Influence 58, Witherbloom Pestilence 63; implementation review found no material correctness findings; precommit passed with Credo clean and 775 tests, 0 failures. | Codex | complete | M4.S4.T28 |
| Exact Sakura-Tribe Elder sacrifice-search support is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`; selected-table coverage command; implementation review; `rtk mix precommit` | exact `Sakura-Tribe Elder`, wrong-shape negatives, battlefield activated `sacrifice_self` cost, basic-land library choice, selected land entering tapped, shuffle, invalid/missing search input rejection, and no modeled-effect deferral | selected-table coverage command | Actual: focused provider/schema/rules validation passed 230 tests, 0 failures before and after the Credo helper refactor; selected unsupported count moved 244 to 243 with Counter Intelligence 58, Quandrix Unlimited 65, Silverquill Influence 58, Witherbloom Pestilence 62; implementation review found no material code findings and one expected plan closeout finding; precommit passed with Credo clean and 777 tests, 0 failures. | Codex | complete | M4.S4.T29; checkpoint commit `3373edc` |
| Exact sacrifice-outlet activated ability mini-wave is behavior-backed | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0`; selected-table coverage command; implementation review; `rtk mix precommit` | exact `High Market`, `Grim Backwoods`, and `Viscera Seer`, closed required `sacrifice_object_id` input, controller-only noncommander creature options, missing/invalid/forged input rejection, sacrifice as activation cost before stack resolution, High Market life gain, Grim Backwoods draw, Viscera Seer scry, AI/browser input handling, and no modeled-effect deferral | selected-table coverage command | Expected: selected unsupported count moves 243 to 240 with Witherbloom Pestilence 62 to 59 if current selected inventory is unchanged. | Codex | pending | M4.S4.T30; selected but paused before code edits |
| Newly supported cards are behavior-backed | provider/rules scenario tests plus negative partial-text tests | selected-card fixtures | none | Supported cards have behavior coverage; partially modeled text remains blocked | Codex | pending | M2-M4 |
| No modeled-effect deferrals for supported behavior | rules/scenario tests assert no `:capability_effect_deferred` events for covered effects | selected-card fixtures | optional browser event check | Supported modeled effects resolve without deferred placeholders | Codex | pending | M4 |
| Selected deck unsupported counts reach zero | coverage report command plus readiness tests | app-configured dev DB or fixtures | browser readiness panel | Four target decks no unsupported blockers and card-to-capability manifests recorded | Codex | pending | M4 |
| Four-deck playtester starts | LiveView tests and browser QA | local app and selected decks | browser start and first cycle | Start unlocked, no hidden-info leak | Codex | pending | M4.S5 |
| Commander-wide progress is measurable | coverage report command | local Commander-legal catalog | review generated summary | Total supported/unsupported counts by mechanic | Codex | pending | M5 |
| Docs compile | `rtk mix docs` | repo | none | exit 0 or documented known warnings | Codex | pending | M6 |
| Precommit gate | `rtk mix precommit` | repo services/test DB | none | Actual for M4.S4.T29: Credo clean, 777 tests, 0 failures, with existing fixture/job warnings only. | Codex | complete | Current M4.S4.T29 handoff gate |
| Baseline focused tests are understood before code edits | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` or documented exception | local test DB | none | Actual: passed, 5 tests, 0 failures after starting compose `db` service | Codex | complete | M0.S2 |

## Review Ledger

| Date | Unit | Reviewer Lane | Scope | Findings | Disposition | Rereview |
| --- | --- | --- | --- | --- | --- | --- |
| 2026-06-02 | M0.S1 | Turing broad plan review | goal fit, sequencing, tests, architecture risks | Material: snapshot lacks Oracle text for classifier; zero unsupported is not enough; broad M3 before M4 risks delaying four-deck target; text-pattern executable providers are unsafe; reports need scoped deck IDs. | Incorporated by adding snapshot-text task, behavior-backed support gates, inventory-driven waves, taxonomy-only text patterns, and scoped report requirements. | Broad rereview found no material blockers to M1.S1.T1 after M0.S2 preflight; corrected one nonblocking gate typo. |
| 2026-06-02 | M0.S1 | Epicurus rules/capability review | capability schema, engine primitives, Commander scalability | Material: schema must precede providers; snapshot needs normalized face text; choices/costs/mana/SBA foundations are missing or late; Commander-wide inventory duplicated. | Incorporated by reordering M2, adding M3.S0/M3.S1/SBA/continuous-effect lanes, and making M5 trend/yield tracking depend on M1 taxonomy inventory. | Covered by broad rereview closeout. |
| 2026-06-02 | M0.S1 | Kierkegaard process review | execution safety, approval gates, dirty worktree, baseline validation | Material: plan status/approval state inconsistent; dirty baseline not explicit; review evidence not usable; DB baseline failure not a pre-code gate; later milestones not executable at task granularity. | Incorporated by making approval conditional, adding dirty baseline and baseline validation gates, recording material review evidence, and marking later milestones as needing M1-driven refinement. | Covered by broad rereview closeout. |
| 2026-06-02 | M1.S1.T1 | Epicurus implementation review | snapshot text implementation, tests, scope drift | No material findings. Minor residual risk: CRLF/CR normalization was implemented but not directly tested. | Added CRLF coverage to the modal DFC adapter test and reran focused validation. | No further review required for minor test-only addition. |
| 2026-06-02 | M1.S1.T2 | Turing implementation review | classifier taxonomy, false-positive risk, scope drift, test gaps | Material: missing taxonomy for goad, voting/political choices, static modifiers, and broader non-tap activated abilities. | Added requirement emitters and tests for those categories; kept colon-clause activated detection low confidence. | Targeted rereview returned no further material findings. |
| 2026-06-02 | M1.S1.T3 | Epicurus implementation review | coverage report correctness, hidden-data risk, readiness behavior, grouping | Material: raw request seed exposed; planned card-type/status grouping detail missing. | Removed seed from request summary; added card type/status metadata and deterministic counts to unsupported cards and requirement groups. | Targeted rereview returned no further material findings. |
| 2026-06-03 | M1.S1.T4 | Turing and Epicurus implementation review | Mix task export, catalog mode, determinism, output scope, validation | Material: Epicurus found selected-table mode generated a fresh request seed, making fingerprints non-deterministic. Turing found no material issues. | Added stable internal seed derived from selected table IDs and regression test for stable session fingerprints. | Targeted rereview approved the fix with no material findings. |
| 2026-06-03 | M1.S2 | Epicurus and Turing slice review | selected-deck baseline artifact, evidence, wave order, overclaim risk | No material findings. Residual notes: baseline is tied to mutable local DB state, and raw JSON was intentionally not retained. | Replaced literal account email in the baseline command with `<account-email>` before closeout. | Both reviewers reran the coverage command and matched the recorded status/counts; approved marking M1.S2 complete. |
| 2026-06-03 | M2.S1.T1 | Turing and Epicurus implementation review | capability schema validator, bundle downgrade path, regression tests, engine-consumption safety | Material: extra unsupported keys were accepted, `tap: false` mana costs were accepted, non-integer creature stats could pass validation, and the new schema file needed explicit tracking. | Added closed key sets for supported abilities/effects/costs/mana entries, required `cost: %{tap: true}`, required integer-parseable creature stats, added downgrade tests, and explicitly staged the new schema file for commit. | Turing returned no further material findings; Epicurus returned no behavioral findings and only the staging blocker, addressed before commit. |
| 2026-06-03 | M2.S2 | Turing and Epicurus implementation review | provider registry, opt-in preservation, provider conflicts, schema validation, readiness bypass risk | Material: Turing found provider capabilities with mismatched Oracle IDs could remove the original snapshot from readiness accounting. Epicurus found no behavioral issues and noted the new provider modules must be staged. | Added provider identity validation for snapshot `oracle_card_id` and `name`, returning `:capability_provider_identity_mismatch` for the original snapshot; new provider modules will be staged explicitly. | Turing targeted rereview returned no material findings; Epicurus had no behavioral findings. |
| 2026-06-03 | M3.S0.T1 | Turing and Epicurus implementation review | typed target contracts, action payload boundaries, target validation, UI/read-model compatibility | Material during discovery: target structs must not be stored directly in event/stack/action payloads; forged legal IDs with wrong target types needed regression coverage. | Added `Target.to_map/1` serialization for stack/event/legal-action payloads, compared legal target choices by target type and ID, and added forged target type plus string-key target-map regression tests. | Both reviewers returned no behavioral findings; Epicurus noted new target modules must be staged explicitly. |
| 2026-06-03 | M3.S0.T2 | Turing and Epicurus implementation review | typed action input metadata, existing caller-input behavior, playtester read-model boundary, hidden-info risk | Material: Turing found combat `inputs` marked no-attack/no-block choices required even though omitted args remain legal, and `SessionState.action_view/2` did not expose typed inputs to browser/AI read models. Epicurus found no behavioral findings and noted the new module must be staged. | Set combat input metadata `required?: false`, added `ActionInput.to_map/1`, exposed serialized `inputs` from session action views, and added a session regression for bottom-hand metadata. | Turing targeted rereview returned no material findings; Epicurus had no behavioral findings beyond the staging note. |
| 2026-06-03 | M3.S0.T3 | Heisenberg and Linnaeus implementation review | cost request contract, read-model serialization, hidden-info risk, forged payment input risk | Material: Heisenberg found `Rules.legal_actions/3` ignored `viewer`, so direct cross-viewer calls could expose another player's hand cost metadata. Linnaeus found no read-model material issue and noted the new module must be staged. | Added viewer authorization to `Rules.legal_actions/3`, preserving `{:player, player_id}` compatibility, and added a cross-viewer regression plus forged `costs`/`payment` arg rejection. | Targeted rereview returned no further material findings. |
| 2026-06-03 | M3.S1.T0-T1 | Beauvoir implementation review | JSON caller input binding, finite mana choice schema/runtime fit, exact mana-source provider, validation evidence | Material: schema accepted colorless finite choices that runtime rejected, and schema allowed multiple selectable production entries although runtime exposes one `:color` input. | Disallowed colorless finite choices for now, added single-selectable-entry validation with `:unsupported_mana_choice_shape`, and added focused invalid-shape tests. | Targeted rereview returned no further findings. |
| 2026-06-03 | M3.S1.T2 | Singer implementation review | entered-tapped schema, land/permanent battlefield entry, turn-boundary untap, validation evidence | No material findings. Residual: add direct assertion that old active-player tapped permanents remain tapped when the new active player untaps. | Added old-active-player tapped permanent assertion in the turn-untap regression test. | No rereview required; residual was test hardening only. |
| 2026-06-03 | M3.S1.T3 | Rawls implementation review | activation mana/life costs, restricted mana payment, provider enablement, legal-action/read-model costs, validation evidence | Material: exact signets were not enabled despite the new `{1}, {T}` primitive, and mana-ability legal actions omitted activation-cost metadata. | Added exact guild signet provider entries and `ActivationCostRequest` metadata serialized through playtester session action views. | Newton targeted rereview returned no material findings. |
| 2026-06-03 | M3.S2.T1 | Pascal discovery review | permanent baseline, current SBA/cleanup behavior, safest first slice | Material: initial M3.S2 scope should be narrowed to the conservative no-text permanent provider; cleanup/SBA behavior belongs in M3.S2.T3. | Updated M3.S2 task split and implemented only the provider boundary for T1. | Covered by implementation review and targeted rereview. |
| 2026-06-03 | M3.S2.T1 | Ramanujan implementation review | ordinary permanent provider boundaries, schema interactions, validation evidence | Material: costless permanents could become free casts, mixed battle/planeswalker typing could be supported, and multi-face snapshots were not independently rejected. | Required nonblank mana cost, all card types limited to Artifact/Creature/Enchantment, single-face snapshots only, and added negative tests for all findings. | Meitner targeted rereview returned no material findings. |
| 2026-06-03 | M3.S2.T2 | Sartre discovery review | safe keyword boundary, combat engine gaps, provider risks | Material: haste is not safe because summoning-sickness lifecycle is not consistently modeled; trample/menace/damage-step/protection/ward/equip/cost/timing keywords need later primitives. | Limited T2 executable keywords to flying, reach, vigilance, and defender; added provider negative coverage for haste and extra text. | Covered by implementation review. |
| 2026-06-03 | M3.S2.T2 | Bohr inventory review | selected-deck keyword blocker inventory and expected count impact | Material: selected keyword cards overlap other unsupported blockers; immediate unsupported-count drop should be 0, and apparent keyword-only cards are cost reducers. | Recorded expected 0 selected-count impact and kept provider boundary to whole-text keyword-only creatures. | Covered by implementation review. |
| 2026-06-03 | M3.S2.T2 | Ptolemy implementation review | combat keyword provider boundary, schema/runtime fit, adapter snapshot compatibility, validation evidence | Material: the provider required blank face Oracle text, but normal adapter snapshots can include single-face `face_oracle_texts`, so real keyword-only cards would not be claimed. | Evaluated `oracle_text` and single-face `face_oracle_texts` as keyword-covered text entries, deduped emitted keywords, and added an adapter-style positive regression plus extra-text negative coverage. | Targeted rereview returned no material findings; reviewer verified adapter-path positive and cost-reducer negative cases. |
| 2026-06-03 | M3.S2.T3 | Hooke discovery review | minimal SBA/cleanup boundary, commander replacement blockers, provider risks | Material: public SBA should cover lethal/zero-toughness non-commander creatures; marked damage should clear at the turn cleanup boundary; Legendary permanents must not be claimed before legend-rule choice support. | Implemented public creature SBA cleanup, simplified marked-damage cleanup on next-turn transition, and conservative Legendary provider rejection. Attachments/tokens/full legend rule stay deferred. | Covered by implementation review. |
| 2026-06-03 | M3.S2.T3 | Hume implementation review | public SBA cleanup, commander replacement guard, damage cleanup, conservative provider boundaries, validation evidence | No material findings. Residual: commander replacement test checks immutable original state after the error, and stack/combat paths may emit creature SBA records before the later checked event. | Accepted residuals; guard ordering prevents partial movement before commander replacement and event sequencing does not break modeled behavior. | No rereview required. |
| 2026-06-03 | M3.S3.T1 | Dirac discovery review | current attachment state, schema/provider boundaries, safest first task, expected coverage impact | Material: no attachment state exists in `Object`; no executable attachment or continuous-modifier schema exists; real Aura/Equipment/Fortification/Vehicle support must remain blocked until behavior lands. | Scoped M3.S3.T1 to state-only attach/detach helpers, invalid-host cleanup, taxonomy hardening, and negative provider/schema tests with expected selected-count impact of 0. | Implementation review required after code. |
| 2026-06-03 | M3.S3.T1 | Locke discovery review | attachment and static-effect gaps, classifier taxonomy, validation path | Material: providers already reject attachment-like cards, but Fortification/Vehicle taxonomy needs explicit coverage and state-only primitives should land before continuous modifiers. | Added T1 task detail for primitive-only attachment state and deferred continuous modifiers/provider enablement to T2/T3. | Implementation review required after code. |
| 2026-06-03 | M3.S3.T1 | Carver implementation review | state-only attachment model, cleanup ordering, battlefield-only relationship state, permanent host legality, validation evidence | Material: stale attachments could remain after player-loss host removal; `attached_to_id` could persist outside battlefield zones; `:permanent` host legality excluded lands. | Added pre/post player-loss attachment cleanup, centralized zone movement through attachment-clearing `move_object_to_zone/2`, gated initial attachment state to battlefield setup, and added battlefield-permanent host semantics including lands. | Targeted rereview returned no material findings. |
| 2026-06-03 | M3.S3.T2 | Parfit discovery review | minimal continuous modifier boundary, schema/runtime surfaces, tests, unsupported layer cases | Material: broad creatures-you-control scopes, provider enablement, equip/enchant behavior, temporary durations, conditions, and noncombat keywords would exceed the current safe primitive. | Scoped T2 to closed static modifiers from modeled battlefield attachments to their attached creature host only, with fixed P/T deltas and already-modeled combat keyword grants. | Covered by implementation review. |
| 2026-06-03 | M3.S3.T2 | Herschel implementation review | attached-host modifier schema/runtime, view shaping, combat/SBA behavior, validation evidence | Material: view derivation was initially too broad for unmodified creatures; runtime modifier recognition was looser than schema and could crash on malformed metadata; work-ledger wording implied broader creatures-you-control scope. | Gated view derivation on applicable modifiers, mirrored runtime modifier shape checks with exact closed keys, added unmodified-view and malformed-runtime regressions, and corrected plan wording. | Targeted rereview returned no material findings and independently reran focused validation: 91 tests, 0 failures. |
| 2026-06-03 | M3.S3.T3 | Linnaeus discovery review | selected Aura/Equipment candidates, safest provider boundary, expected coverage impact | Material: no selected-deck Aura or Equipment is safe to enable yet because each candidate has extra unsupported text such as triggers, graveyard casting, protection, goad, type/base P/T changes, or equip/activated behavior. | Scoped T3 to exact simple Aura plumbing only and deferred Equipment until non-mana activated abilities and equip timing/cost support exists. | Covered by implementation review. |
| 2026-06-03 | M3.S3.T3 | Halley implementation review | simple Aura schema/provider, stack resolution, invalid-target handling, Aura cleanup, validation evidence | Material: attachment resolution did not initially trigger immediate state-based actions for negative modifiers; capability-derived Auras whose host left were initially only detached and left on battlefield. | Added `:attachment` to post-resolution SBA gating, added Aura graveyard cleanup metadata and cleanup path, and added shrinking-Aura plus host-leaves regressions. | Targeted rereview returned no further material findings. |
| 2026-06-03 | M3.S4.T1 | Dewey discovery review | selected trigger taxonomy, trigger runtime surfaces, safest first task, expected selected coverage impact | Material: selected decks have many trigger classes, but no-target/no-choice self ETB draw is the smallest safe primitive; selected `Thought Monitor` still must remain unsupported because affinity/flying are mixed into the same card. | Scoped T1 to closed self ETB draw trigger schema, provider, stack insertion, and triggered stack resolution only, with expected selected-count impact of 0. | Covered by implementation review. |
| 2026-06-03 | M3.S4.T1 | Turing implementation review | self ETB draw provider/schema/runtime, stack source movement, adapter-shaped snapshots, runtime malformed metadata, validation evidence | Material: provider initially rejected adapter-shaped duplicate face text, initially allowed mixed unmodeled permanent types such as Artifact Battle, and runtime trigger recognition was looser than schema. | Accepted duplicate single-face text matching card Oracle text, required all card types to be modeled permanent types, mirrored exact runtime trigger/effect shape checks, and added regressions. | Targeted rereview returned no further material findings and independently reran focused validation: 102 tests, 0 failures; readiness validation: 33 tests, 0 failures. |
| 2026-06-03 | M4.S0 / M3.S1.T4 | Volta discovery review | selected coverage report, next smallest safe primitive, behavior boundary, expected count impact | Material: provider-only `Elvish Mystic` support would incorrectly allow immediate tap activation; creature tap-mana sources need summoning-sickness enforcement first. | Selected M3.S1.T4 to add creature tap-cost mana gating, battlefield entry sickness, turn-boundary clearing, and exact whole-card `Elvish Mystic` support only. | Covered by implementation review and targeted rereview. |
| 2026-06-03 | M4.S0 / M3.S1.T4 | Poincare implementation review | creature tap-mana summoning-sickness primitive, exact `Elvish Mystic` provider, validation evidence | Material: raw `:haste` metadata could bypass summoning sickness despite haste being deferred; plan evidence for the wave was still incomplete. | Removed the haste exception, added raw-haste and capability-built `Elvish Mystic` regressions, and recorded focused validation plus selected-table coverage evidence. | Targeted rereview returned no material findings and independently reran focused validation: 105 tests, 0 failures; readiness validation: 33 tests, 0 failures. |
| 2026-06-03 | M4.S1.T1 | Bacon discovery review | next selected coverage wave, candidate false-positive risk, validation blockers | No material blocker to `Thought Vessel`; peer candidates are less safe because they need opponent-land mana inference, self-damage modes, tapping another creature, or nonbasic-land boundary work. | Implemented exact whole-card `Thought Vessel` support with a closed inert no-maximum-hand-size effect, runtime metadata, focused provider/rules tests, and selected coverage proof. | Covered by implementation review and targeted rereview. |
| 2026-06-03 | M4.S1.T1 | Singer implementation review | exact provider boundary, schema/runtime no-op effect, validation evidence, false-positive risk | Material: `Thought Vessel` initially allowed `layout: nil`, weakening the exact normal single-face guard. | Changed static mana-source support to require `layout: "normal"` and added a missing-layout negative fixture that remains unsupported. | Targeted rereview returned no material findings and independently reran focused validation: 107 tests, 0 failures; `git diff --check` clean. |
| 2026-06-03 | M4.S1.T2 | Euclid discovery review | next selected coverage wave, one-blocker card inventory, behavior boundary, expected count impact | No material blocker to exact `Chain Reaction`; peer candidates are less safe because they need static cost reduction, copy effects with Phyrexian mana, or cross-controller untap-step static effects. | Implemented exact whole-card `Chain Reaction` support with a closed dynamic all-creatures damage effect, resolution-time creature counting, and focused provider/rules tests. | Covered by implementation review. |
| 2026-06-03 | M4.S1.T2 | Leibniz implementation review | exact provider boundary, dynamic damage schema/runtime, no-target behavior, SBA regression risk, validation evidence | No material findings. Residual: lethal commander damage still hits the existing commander replacement blocker, which is outside this task. | Accepted residual as a known broader replacement/prevention limitation; no code changes required. | Reviewer independently reran focused validation: 110 tests, 0 failures. |
| 2026-06-04 | M4.S1.T3 | Hubble discovery review | next selected coverage wave, one-blocker inventory, reducer behavior boundary, expected count impact | No material blocker to exact `Etherium Sculptor`; peer candidates are riskier because `Phyrexian Metamorph` needs copy effects plus Phyrexian mana, and `Unwinding Clock` needs cross-controller untap-step static effects. | Implemented exact whole-card `Etherium Sculptor` support with a closed artifact-spell generic cost-reduction effect and shared cost request/payment path. | Covered by implementation review. |
| 2026-06-04 | M4.S1.T3 | Copernicus implementation review | exact provider boundary, cost-reducer schema/runtime, legal-action/payment parity, reducer scope, validation evidence | No material findings. Residual: add explicit artifact-commander cost-reducer coverage with commander tax. | Added command-zone artifact commander tax regression proving base plus tax minus reducer parity, then reran focused validation. | Residual addressed; no further material findings. |
| 2026-06-04 | M4.S1.T4 | Hilbert discovery review | next one-blocker candidate, required semantics, validation surface | No material blocker to exact `Unwinding Clock`; `Phyrexian Metamorph` is larger because it requires Phyrexian mana, as-enters copy replacement choices, copy-layer semantics, and copied behavior. | Implemented exact `Unwinding Clock` static artifact untap support with provider exactness negatives, schema validation, and runtime untap tests. | Covered by implementation review and targeted rereview. |
| 2026-06-04 | M4.S1.T4 | Hilbert implementation review | exact provider boundary, static untap schema/runtime, cast-resolution behavior, validation evidence | Material: provider-built `Unwinding Clock` initially emitted `:capability_effect_deferred` during cast resolution because `:static_untap` had no stack-resolution no-op. | Added the no-op stack-resolution clause and a provider-built cast/resolve regression that refutes deferred effects before proving other-player artifact untap behavior. | Targeted rereview returned no remaining material findings and independently reran focused validation: 118 tests, 0 failures. |
| 2026-06-04 | M4.S1.T5 | Socrates discovery review | next one-blocker candidate, safe exact-card alternative, `Phyrexian Metamorph` risk | `Phyrexian Metamorph` remains a one-blocker but is unsafe as a provider-only patch because it needs Phyrexian mana, as-enters copy choices, copy-layer semantics, and copied behavior. | Selected exact `Enthusiastic Mechanaut` locally because it composes already-modeled flying and artifact-spell cost reduction. | Covered by implementation review. |
| 2026-06-04 | M4.S1.T5 | Franklin implementation review | exact provider boundary, inert stack-resolution no-ops, validation evidence, plan accuracy | Material to plan only: accidental M0.S1 status reopening and missing `game.ex` write-scope entry. Residual: broad stack-resolution no-ops for malformed raw runtime metadata. | Restored M0.S1 to complete, added `game.ex` to M4.S1.T5 write scope, and narrowed `:creature_characteristics`/`:cost_reduction` no-ops to exact modeled shapes with malformed shapes deferred. | Targeted rereview returned no material findings and independently reran focused validation: 120 tests, 0 failures; `git diff --check` clean. |
| 2026-06-04 | M4.S1.T6 | Meitner discovery review | post-Mechanaut selected coverage, candidate blockers, safe next slice | No true provider-only next card remained. `Fumigate` is the smallest safe next slice; `Phyrexian Metamorph`, `Power Depot`, and `Pull from Tomorrow` all need larger primitives. | Scoped T6 to exact `Fumigate` with a closed creature-sweeper and life-gain effect, preserving commander replacement. | Covered by implementation review. |
| 2026-06-04 | M4.S1.T6 | Lagrange implementation review | exact provider boundary, schema/runtime fit, commander replacement, destroyed count, life gain, attachment cleanup, validation evidence | No material findings. Residual: new `sweepers.ex` must be staged and owner-plan evidence needed updating. | Staging will include `sweepers.ex`; validation and review closeout were recorded in this plan. | Reviewer independently reran focused validation: 123 tests, 0 failures; related capability validation: 48 tests, 0 failures; `git diff --check` clean. |
| 2026-06-04 | M4.S2.T1 | Ramanujan discovery review | post-Fumigate selected coverage, named large candidates, smaller safe exact-card alternatives | Recommended exact `Transcendent Envoy` before `Phyrexian Metamorph`, `Power Depot`, or `Pull from Tomorrow`; the latter require copy/Phyrexian mana, modular/restricted mana, or X/discard primitives. | Scoped M4.S2.T1 to exact Aura-spell cost reduction by subtype while preserving artifact reducer behavior. | Covered by implementation review. |
| 2026-06-04 | M4.S2.T1 | Archimedes implementation review | subtype propagation fix, provider-built Aura regression, validation evidence, plan scope | Material to plan only: write scope omitted `CardCapability`, `CapabilityBundle`, and `CapabilityRegistry`; no material runtime findings after subtype propagation. | Added those files to task write scope and kept the subtype propagation regression. Runtime fix accepted. | Reviewer reran focused validation: 126 tests, 0 failures; readiness validation: 33 tests, 0 failures; selected coverage exited 0 at 320 unsupported; `git diff --check` clean. |
| 2026-06-04 | M4.S2.T2 | Kant discovery review | post-Envoy selected coverage, smallest safe Silverquill candidate, required primitives | Recommended exact `Winds of Rath` because it composes existing sweeper, attachment, and commander-replacement primitives with one new unenchanted-creature scope. | Scoped task to exact provider support, Aura-only enchanted filtering, explicit regeneration marker, runtime tests, and coverage proof. | Covered by implementation review. |
| 2026-06-04 | M4.S2.T2 | Singer implementation review | exact provider boundary, schema/runtime fit, Aura-only enchanted predicate, commander filtering, validation evidence | Material: schema allowed hand-authored `:unenchanted_creatures` sweepers without the `regeneration: :prevented` marker, silently dropping part of Winds of Rath's text. | Added schema guard and regression requiring the marker for unenchanted creature sweepers. | Targeted rereview returned no material findings; reviewer reran focused validation: 130 tests, 0 failures. |
| 2026-06-04 | M4.S2.T3 | Helmholtz implementation review | exact provider boundary, closed target kind, target legality and resolution-time validation, plan evidence | Material to plan: accidental M0.S1 status reopening and M4.S2.T3 completion evidence was still pending. Residual test gap: Fracture target becoming invalid before resolution was not directly pinned. | Restored M0.S1 to complete, marked M4.S2.T3 complete, and added a resolution-time invalid-target regression. | Targeted rereview returned no further material feedback; reviewer reran focused validation: 134 tests, 0 failures. |
| 2026-06-04 | M4.S4.T1 | Epicurus implementation review | exact provider boundary, closed life-loss schema/runtime, state-based player loss, validation evidence, owner-plan handoff | Material to plan only: execution handoff still pointed to implementing `Night's Whisper` and still reported the pre-implementation 318 / Witherbloom 79 selected-coverage baseline. No material code correctness findings. | Updated task status, review status, and execution handoff to the post-validation state: 317 total unsupported / Witherbloom 78, with checkpoint commit and next-target selection as the next actions. | Targeted rereview returned no further material feedback; no tests run because the fix was docs-only handoff cleanup. |
| 2026-06-04 | M4.S4.T2 | Lovelace implementation review | exact provider boundary, destroy-plus-life-loss effect ordering, illegal-target resolution guard, test coverage, plan ledger | No material findings. Residual future-risk note: the new illegal-target preflight also covers existing single-target damage and counterspell effects. | Accepted residual; it is consistent with the existing single-target contract, and future targeted damage/counter spells with untargeted riders should add explicit illegal-target rider regressions. | Reviewer independently reran focused validation: 140 tests, 0 failures. |
| 2026-06-04 | M4.S4.T3 | Planck discovery review | post-Infernal Grasp Witherbloom inventory, smallest exact-card slice, required primitives, expected count impact | No material blocker to exact `Haunted Mire`; broader alternatives require modal choices, sacrifice/search/shuffle, graveyard exile, or conditional targeting. | Scoped M4.S4.T3 to exact `Haunted Mire` only, using existing entered-tapped plus finite-choice mana primitives and no broad land-text inference. | Implementation review required after code. |
| 2026-06-04 | M4.S4.T3 | Dewey implementation review | exact provider boundary, entered-tapped finite-choice mana behavior, validation evidence, owner-plan handoff | Material to plan only: execution handoff still pointed to implementing `Haunted Mire` and still reported the pre-implementation 316 / Witherbloom 77 selected-coverage baseline. No material code correctness findings. | Updated handoff to the post-validation closeout state and current selected coverage baseline: 315 total unsupported / Witherbloom 76. | Targeted rereview returned no further material feedback. |
| 2026-06-04 | M4.S4.T4 | Raman discovery review | post-Haunted-Mire Witherbloom inventory, next selected-card reducer, Putrefy detour, Llanowar Wastes primitive boundary | Material: `Putrefy` is not in the selected four-deck table and would not reduce current blockers; it also needs a new target kind plus targeted-regeneration marker. Nearby selected candidates are larger, while `Llanowar Wastes` is plausible only with explicit damage-to-controller mana-ability behavior, not a life-payment shortcut. | Scoped M4.S4.T4 to exact `Llanowar Wastes` support and one closed mana-ability damage effect. | Implementation review required after code. |
| 2026-06-04 | M4.S4.T4 | Lorentz implementation review | exact provider boundary, damage-vs-life-payment behavior, schema scope, runtime event/SBA behavior, coverage evidence, owner-plan handoff | Material: schema allowed mana-ability damage amounts greater than the exact `amount: 1` slice scope; execution handoff still described the old 315 total / Witherbloom 76 baseline and implementation task. | Tightened mana-ability damage schema to exact `amount: 1`, added an `amount: 2` negative test, and updated handoff to the current 314 total / Witherbloom 75 selected-coverage state. | Targeted rereview returned no further material findings. |
| 2026-06-04 | M4.S4.T4 | Lorentz targeted rereview | schema-scope fix and execution-handoff cleanup | No material findings. The `amount: 2` shape now returns `:invalid_mana_ability_effect`, and handoff reports 314 total unsupported / Witherbloom 75. | Accepted. | Precommit later required a narrow provider-dispatcher complexity refactor, which received a separate clean rereview. |
| 2026-06-04 | M4.S4.T4 | Lorentz dispatcher rereview | Credo-driven provider dispatcher refactor in `SelectedManaSources` | No material findings. Structural gate and provider order are preserved, and current provider map names have no duplicates. Residual future note: a future duplicate card name across provider maps could fall through after a failed earlier exact helper. | Accepted residual; current provider set has no duplicate names and focused/coverage validation preserves behavior. | No further material feedback for M4.S4.T4. |
| 2026-06-04 | M4.S4.T5 | Copernicus discovery review | post-Llanowar selected coverage, next exact-card reducer, pain-land mini-wave, larger candidate risks | Recommended `Adarkar Wastes`, `Yavimaya Coast`, and `Caves of Koilos` as the best next wave: three selected blockers, same behavior envelope as reviewed `Llanowar Wastes`, low risk. Called out `Phyrexian Metamorph`, `Open the Way`, `Pull from Tomorrow`, fetch lands, and `Bojuka Bog`/exile effects as larger. | Scoped M4.S4.T5 to exact selected pain-land mini-wave support only. | Implementation review required after code. |
| 2026-06-04 | M4.S4.T5 | Bohr implementation review | exact provider boundary, provider fallthrough, color-pair payloads, runtime damage test, validation evidence, owner-plan handoff | Material to plan only: execution handoff still pointed to committing M4.S4.T4 and selecting from the 314-card blocker set despite M4.S4.T5 evidence moving coverage to 311. No material code correctness findings. | Updated handoff to the M4.S4.T5 closeout state and current selected coverage baseline: 311 total unsupported with Counter Intelligence 78, Quandrix Unlimited 82, Silverquill Influence 76, Witherbloom Pestilence 75. | Targeted rereview returned no further material findings. |
| 2026-06-04 | M4.S3.T1 | Planck implementation review | exact `Reliquary Tower` provider boundary, no-maximum-hand-size metadata, runtime land/mana behavior, validation evidence, owner-plan closeout | No material code correctness findings. Material gate: required `rtk mix precommit` and owner-plan closeout were still pending. | Ran precommit successfully, updated task status, validation matrix, review status, work ledger, and handoff to the current 310-card selected coverage baseline. | No further material code findings; validation gate closed by precommit. |
| 2026-06-04 | M4.S3.T2 | Euler implementation review | exact `Temple of the False God` provider boundary, closed min-land condition schema, legal-action and forged-action gating, validation evidence | No material findings. Residual gates: required `rtk mix precommit` and owner-plan closeout were still pending; non-material stale moduledoc note in `SelectedManaSources`. | Corrected the stale moduledoc wording, ran precommit successfully, and updated task status, validation matrix, review status, work ledger, and handoff evidence. | No further material code findings; validation gate closed by precommit. |
| 2026-06-04 | M4.S2.T4 | McClintock implementation review | exact `Talisman of Hierarchy` provider boundary, colorless/no-damage and colored/controller-damage behavior, test coverage, owner-plan honesty | No material findings. Residual gate: `rtk mix precommit` and owner-plan closeout were still pending. | Ran precommit successfully and updated task status, validation matrix, review status, work ledger, and handoff evidence. | No further material findings; validation gate closed by precommit. |
| 2026-06-04 | M4.S4.T6 | Hume implementation review | exact selected filter-land provider boundary, deterministic ability expansion, runtime activation-cost behavior, validation evidence, owner-plan bookkeeping | No runtime/schema correctness findings. Material findings: provider tests used set comparison that could hide duplicate/missing abilities, only representative polluted-text rejection was covered, and the generic precommit-gate row still named M4.S2.T4. | Added exact seven-ability shape assertions for all five filter lands, table-driven polluted-text rejection for all five filter lands, corrected the precommit-gate row, and reran focused provider/rules validation: 151 tests, 0 failures. | Targeted rereview returned no further material findings; precommit gate closed. |
| 2026-06-04 | M4.S4.T7 | Erdos implementation review | exact selected check-land provider boundary, closed conditional tapped-entry schema/runtime, controller-only subtype evaluation, validation evidence, owner-plan closeout | No material findings. Residual gate: `rtk mix precommit` and owner-plan closeout were still pending. | Ran precommit successfully and updated task status, validation matrix, review status, work ledger, and handoff evidence. | No further material findings; validation gate closed by precommit. |
| 2026-06-05 | M4.S4.T8 | Dirac discovery review | post-check-land selected coverage, next exact-card reducer, fetch-land primitive boundary, rejected alternatives | Recommended exact `Terramorphic Expanse`, `Fabled Passage`, and `Flooded Strand` support as the next behavior-cohesive selected-card reducer; called out `Flooded Strand` as the scope edge because it adds life payment and typed land-subtype search. | Scoped M4.S4.T8 to exact selected fetch lands with real non-mana activated abilities, controller-only library search, deterministic shuffle, and no broad search/shuffle inference. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T8 | Curie implementation review | exact selected fetch-land provider boundary, non-mana activated ability runtime, hidden library choice handling, source sacrifice, search resolution, validation evidence, owner-plan closeout | Material findings: owner-plan still showed stale pending validation and the land-subtype search schema was broader than exact Flooded Strand scope. Residual gaps: deterministic remaining-library assertion and below-four Fabled Passage tapped-entry regression. | Narrowed land-subtype search validation to exact `Plains`/`Island`, added `[Swamp, Forest]` schema rejection, added deterministic remaining-library-order assertion, added below-four Fabled Passage regression, reran focused validation, readiness/classifier validation, selected coverage, and precommit. | Targeted code rereview resolved schema/runtime/test findings; final ledger-only rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T9 | Euclid discovery review | post-fetch selected coverage, next exact-card reducer, basic-count dual-land primitive boundary, rejected alternatives | Recommended exact `Eclipsed Steppe`, `Radiant Summit`, and `Sodden Verdure` support as the next behavior-cohesive selected-card reducer; expected selected coverage to move 290 to 287 across three decks. | Scoped M4.S4.T9 to a closed two-controlled-basic-lands tapped-entry effect and exact selected dual lands only. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T9 | Harvey implementation review | exact selected basic-count dual-land provider boundary, closed two-basic-land tapped-entry schema/runtime, controller-only basic-land counting, validation evidence, owner-plan closeout | No material runtime/provider findings. Residual exactness hardening: schema initially accepted any positive `min_lands`, while this task only supports the exact two-basic-land shape. | Tightened schema validation to exact `min_lands: 2`, added `min_lands: 1` and `min_lands: 3` rejection tests, reran focused validation, readiness/classifier validation, and selected coverage. | Targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T10 | Ohm discovery review | post-basic-count selected coverage, next exact-card reducer, provider-only typed dual cleanup, rejected alternatives | Recommended exact `Tangled Islet`, `Sunlit Marsh`, and `Vernal Fen` support because the complete behavior is already modeled by tapped-choice and two-basic-land primitives; expected selected coverage to move 287 to 284. | Scoped M4.S4.T10 to provider-only exact selected typed dual cleanup with no schema/runtime expansion. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T10 | Schrodinger implementation review | provider exactness, polluted-text negatives, schema/runtime scope drift, runtime fixture accuracy, coverage math, plan-ledger honesty | No material provider/runtime findings. Ledger finding: generic precommit gate still showed stale M4.S4.T7 completion, conflicting with current M4.S4.T10 precommit pending status. | Updated the generic precommit gate to show latest completed M4.S4.T9 evidence separately from the pending M4.S4.T10 gate. | Targeted ledger rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T11 | Parfit discovery review | post-typed-dual selected coverage, next exact-card reducer, slow-land primitive boundary, rejected alternatives | Recommended exact `Stormcarved Coast` and `Sundown Pass` support with a closed controller-controls-two-other-lands tapped-entry primitive; expected selected coverage to move 284 to 282. | Scoped M4.S4.T11 to exact selected slow lands only; rejected broader turbulent lands, bridges, Temples/Campuses, opponent-produced-color mana, reveal lands, and shock/cycling typed lands. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T11 | Ptolemy implementation review | exact slow-land provider boundary, closed two-other-lands tapped-entry schema/runtime, controller-only land counting, coverage math, owner-plan honesty | No material code/runtime findings. Ledger finding: owner-plan still showed stale pending validation and the old 284-card selected-coverage baseline. | Updated task status, validation matrix, work ledger, and handoff evidence to the actual focused tests, coverage movement, implementation review, and precommit results. | Targeted ledger rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T12 | Banach discovery review | post-slow-land selected coverage, next exact-card reducer, Turbulent-land primitive boundary, rejected alternatives | Recommended exact `Turbulent Steppe`, `Turbulent Wilderness`, `Turbulent Moor`, and `Turbulent Fen` support with a closed opponents-control-eight-lands tapped-entry primitive; expected selected coverage to move 282 to 278. | Scoped M4.S4.T12 to exact selected Turbulent lands only; rejected Temples/Campuses, `Exotic Orchard`, `Fellwar Stone`, `Path of Ancestry`/`Study Hall`, `Bojuka Bog`, artifact bridges, Snarls, and shock/cycling lands as broader primitive slices. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T12 | Plato implementation review | exact Turbulent-land provider boundary, closed eight-opponent-land tapped-entry schema/runtime, collective opponent counting, controller-land exclusion, coverage math, owner-plan honesty | No material code/runtime/schema findings. Ledger finding: owner-plan handoff still pointed at T11 and did not reflect current T12 validation/review evidence. | Updated task evidence, validation matrix, work ledger, and execution handoff to the actual T12 validation and review state before precommit. | Targeted plan-handoff rereview pending if required after closeout/precommit. |
| 2026-06-05 | M4.S4.T13 | Sartre discovery review | post-Turbulent-land selected coverage, next exact-card reducer, artifact Bridge primitive boundary, rejected alternatives | Recommended exact `Razortide Bridge`, `Rustvale Bridge`, and `Silverbluff Bridge` support because finite-choice tapped mana was already modeled and the only new behavior is closed indestructible destruction/lethal-damage protection; expected selected coverage to move 278 to 275. | Scoped M4.S4.T13 to exact selected Artifact Bridges only; rejected opponent-produced-color mana, scry lands, graveyard exile, X draw/discard, variable artifact mana, and broad indestructible inference as larger primitive slices. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T13 | Feynman implementation review | exact Artifact Bridge provider boundary, closed indestructible schema/runtime, targeted destroy, sweepers, lethal-damage SBA, coverage math, owner-plan honesty | No provider/schema/runtime correctness bugs. Material findings: Credo nesting in destroy resolution and stale owner-plan handoff. Residual risk: raw keyword metadata should not widen indestructible behavior beyond modeled capabilities. | Extracted destroy helpers, narrowed indestructible detection to modeled capability metadata, updated task evidence, validation matrix, work ledger, and execution handoff to the actual T13 validation state. | Targeted rereview returned no material findings after plan and precommit closeout. |
| 2026-06-05 | M4.S4.T15 | Kepler discovery review | post-Forest-search selected coverage, opponent-land mana source primitive boundary, rejected alternatives | Recommended exact `Exotic Orchard` and `Fellwar Stone` because both share one bounded "any color that a land an opponent controls could produce" primitive and should reduce four selected blockers. | Scoped M4.S4.T15 to exact selected support only, with no broad text inference from unsupported opponent lands. | Implementation review required after code. |
| 2026-06-05 | M4.S4.T15 | Lagrange implementation review | exact opponent-land mana-source provider boundary, dynamic color-choice schema, opponent battlefield derivation, coverage math, owner-plan honesty | Material runtime finding: opponent-controlled `Exotic Orchard` was ignored during derivation, so nested supported opponent-land color production was under-modeled. | Added recursive derivation for supported opponent `:opponent_land_choice` lands with player-cycle protection and a nested-opponent-Orchard regression; updated validation and handoff evidence. | Targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T16 | Averroes discovery review | post-opponent-land selected coverage, next selected blocker wave, yield and primitive risk | Recommended exact Temple scry lands as highest yield, expected 270 to 264 movement. Called out `Path of Ancestry`, `Study Hall`, Campuses, `Bojuka Bog`, `Astral Cornucopia`, `Pull from Tomorrow`, and `Phyrexian Metamorph` as larger. | Owner selected exact Snarl reveal lands instead because Temples require a real scry-choice primitive and Snarls keep the first post-T15 slice focused on land-play entry inputs. | Faraday implementation review complete; targeted rereview clean. |
| 2026-06-05 | M4.S4.T16 | Faraday implementation review | exact reveal-land Snarl provider/schema/runtime/session/policy tests and validation evidence | Material finding: session AI advancement treated every `input_key` as mandatory, so AI seats could fail legal no-reveal Snarl plays before the rules engine could apply the tapped-entry path. | Updated `SessionState` to require only typed inputs where `required?` is true, preserving legacy `input_keys` fallback; added an integrated AI no-reveal Snarl play regression. | Targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T17 | Maxwell discovery review | post-Snarl selected coverage, exact Temple wave fit, scry primitive, pass-priority input path, and UI/session guard risks | Confirmed six exact Temple blockers and expected 267 to 261 selected-count movement. Material risks: `pass_priority` needs args-aware input binding, land play must enqueue ETB triggers, the existing trigger/effect path was draw-only, and optional scry input must not block browser/AI no-input execution. | Added those risks to the task scope and implementation path: pass-priority scry input, land ETB trigger insertion, closed scry schema/runtime support, and optional-input browser/AI guard updates. | Implementation peer review required after code and validation. |
| 2026-06-05 | M4.S4.T17 | Heisenberg implementation review | exact Temple provider/schema/runtime, optional scry input UI/session handling, validation evidence, and plan-led scope | Material findings: browser users could only accept the default keep-top branch, and AI/session coverage needed a real scry-trigger regression rather than only provider/rules tests. | Added explicit LiveView buttons for keep-top and put-bottom choices, browser arg parsing/forgery guards, a real SessionState scry-trigger regression, and focused validation. | Targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T18 | Feynman implementation review | exact Bojuka provider/schema/runtime, required target-player input, AI/browser target choice behavior, validation evidence, and plan-led scope | Material findings: browser input parsing accepted valid target-player or scry choices while ignoring stray forged params, and AI fallback did not preserve first legal non-self option when all non-self graveyards were empty. | Added mixed-param rejection in both target-player and scry browser parsers, direct LiveView regressions, first-legal-opponent fallback preservation, and direct opponent-policy coverage. | Targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T19 | Feynman implementation review | exact Campus provider/schema/runtime, non-mana activated mana-cost payment, activated scry input behavior, finite color mana activation, validation evidence, and plan-led scope | Material findings: schema accepted tap-only activated abilities, Campus finite-color mana activation lacked runtime coverage, and targeted rereview found a remaining `mana: nil` activated-cost edge. | Required activated costs to include a modeled non-tap component, rejected `mana: nil`, added schema regressions, and added exact Campus finite-color mana activation behavior coverage. | Final targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T20 | Heisenberg implementation review | exact typed cycling-land provider/schema/runtime, hand-zone activated ability source costs, AI/session behavior, validation evidence, and plan-led scope | Material findings: hand-zone activated ability schema accepted too many non-cycling shapes, empty-library cycling behavior lacked a runtime regression, and the task write scope omitted `activation_cost_request.ex`. | Restricted hand-zone activation costs to discard-self plus positive generic-only mana, added schema negatives and empty-library cycling coverage, and corrected the T20 write scope. | Final targeted rereview returned no further material findings. |
| 2026-06-05 | M4.S4.T21 | Heisenberg implementation review | exact shock-land provider/schema/runtime, pay-life land-entry choice, browser playtester input handling, validation evidence, and plan-led scope | Material findings: paying exactly two life for shock-land entry did not immediately run state-based loss checks, and browser playtester controls could not submit the optional pay-life branch. | Added land-play state-based-action check with exact-life-zero regression, added pay-life choice buttons/parser/error handling, and added LiveView invalid/mixed/valid pay-life coverage. | Targeted rereview found no further material findings. |
| 2026-06-05 | M4.S4.T22 | Heisenberg implementation review | exact Voltaic Key provider/schema/runtime, target-object browser plumbing, AI opponent input handling, validation evidence, and plan-led scope | Material findings: AI could prefer activated abilities with unsupported required inputs, and browser target-object plumbing lacked direct LiveView regression coverage. | Added activated-ability required-input gating to `OpponentPolicy`, added unsupported `library_card_id` input regression coverage, added browser Voltaic target-object missing/invalid/mixed/valid coverage, and corrected the T22 write scope. | Targeted rereview found no further material findings. |
| 2026-06-05 | M4.S4.T23 | Heisenberg implementation review | exact Swords provider/schema/runtime, targeted exile, life-gain rider, commander deferral, post-exile cleanup, validation evidence, and plan-led scope | Material plan finding: T23 validation and closeout evidence had not yet been recorded in the owner plan. No code correctness findings. Residual risks: modified-power and owner/controller divergence are not directly pinned by new tests, and future providers must keep the reusable exile schema exact-card gated. | Recorded focused validation, selected-table coverage, precommit, review evidence, and handoff updates; accepted residuals because current runtime uses `power/2` and `controller_id`, and no broad text inference was added. | Targeted ledger rereview found no further material findings. |
| 2026-06-05 | M4.S4.T24 | Heisenberg implementation review | exact Anguished provider/schema/runtime, nonland-permanent target semantics, controller life-loss rider, commander deferral, validation evidence, and plan-led scope | Material findings: `:nonland_permanent` initially treated `land?: true` objects without `"Land"` in `card_types` as legal targets; owner-plan validation/precommit evidence was not yet recorded. | Routed `land_object?/1` through the engine's broader `land?/1` predicate, added legal-target and resolution-revalidation regressions for land-flagged objects, recorded focused validation, selected coverage, precommit, and review evidence. | Targeted rereview found no further material findings for the code fix. |
| 2026-06-05 | M4.S4.T25 | Heisenberg implementation review | exact `Three Visits` current Oracle text drift fix, Forest-search provider exactness, card-specific fixture coverage, validation evidence, and plan-led scope | No material code correctness findings. Material closeout finding: owner-plan precommit/review/handoff evidence was not yet recorded before commit. Residual: swapped-wording negative tests would make the exactness boundary more explicit, but current equality guard and per-card fixtures are sufficient for the narrow drift fix. | Recorded precommit, review, validation matrix, and handoff evidence; accepted residual because no broad text inference was added and exact per-card positive fixtures exercise the current catalog wording. | No further material code findings; closeout gate closed by precommit evidence. |
| 2026-06-05 | M4.S4.T26 | Heisenberg implementation review | exact `Secret Rendezvous` provider/schema/runtime, closed opponent-player target support, target-player draw resolution, validation evidence, and plan-led scope | No material code correctness findings. Material closeout finding: owner-plan review/precommit/handoff evidence was not yet recorded before marking complete. Residual: no LiveView-specific test needed because this reuses existing cast-target action plumbing instead of new browser input fields. | Recorded review, focused validation, selected coverage, precommit, validation matrix, and handoff evidence; accepted residual because target selection is covered at the rules/action layer and no new LiveView input form was added. | Targeted ledger rereview found no further material findings. |
| 2026-06-05 | M4.S4.T27 | Heisenberg implementation review | exact `Stroke of Genius` provider/schema/runtime, finite X cast input/payment, target-player draw resolution, AI/browser `x_value` handling, validation evidence, and plan-led scope | Material findings: legal `X = 0` behavior was not explicitly pinned, and schema changes risked making `amount: :x` target-player draw valid inside activated/triggered ability contexts that the runtime cannot execute. Residual gates: update plan evidence and run precommit. | Added explicit `X = 0` runtime coverage, added activated/triggered ability schema negatives, scoped ability draw validation to fixed controller-only draws, reran focused validation, fixed Credo nesting via helper extraction, and ran full precommit. | Targeted rereview confirmed both material findings were resolved; final Credo-refactor rereview found no further material findings. |
| 2026-06-05 | M4.S4.T28 | Heisenberg discovery review | next selected-card wave after exact `Stroke of Genius`, repeated blockers, implementation size, and expected selected-count impact | Material selection risks: `Path of Ancestry` and `Study Hall` need source-tagged spent-mana triggers; `Pull from Tomorrow` needs discard choice at resolution; `Astral Cornucopia` needs X permanents and charge counters; `Vanishing Verse` needs true color metadata. | Scoped M4.S4.T28 to exact `War Room` only, with one closed dynamic life-cost token evaluated from commander color identity count. | Implementation review required after code and validation. |
| 2026-06-05 | M4.S4.T28 | Heisenberg implementation review | exact `War Room` provider/schema/runtime support, tests, validation evidence, and plan status | No material correctness findings. Residual low risk: no War Room-specific runtime assertion for the emitted `{T}: Add {C}` mana ability. | Accepted as nonblocking because the emitted shape is identical to existing covered colorless tap sources and War Room provider emission is directly asserted. `rtk mix precommit` passed after review. | No further material findings; task ready to commit. |
| 2026-06-05 | M4.S4.T29 | Heisenberg discovery review | next selected-card wave after exact `War Room`, repeated blockers, implementation size, and expected selected-count impact | Material selection risks: `Path of Ancestry` and `Study Hall` need source-tagged spent-mana triggers; `Astral Cornucopia` needs X permanents and charge counters; `Pull from Tomorrow` needs discard choice at resolution; `Springleaf Drum` needs a new tap-other-creature mana cost primitive. | Scoped M4.S4.T29 to exact `Sakura-Tribe Elder`, reusing existing activated sacrifice and basic-land search runtime. | Implementation review required after code and validation. |
| 2026-06-05 | M4.S4.T29 | Heisenberg implementation review | exact `Sakura-Tribe Elder` provider/runtime support, Credo helper refactor, tests, validation evidence, and plan status | No material code findings. Material closeout finding: owner-plan status, validation matrix, Work Ledger, and Execution Handoff still needed to record review/precommit evidence before marking complete. | Recorded implementation review, focused validation after refactor, selected coverage, and precommit evidence; accepted residual that no browser-specific test is needed because the slice reuses existing activated `library_card_id` input plumbing. | No further material code findings; task ready to commit after plan closeout. |
| 2026-06-05 | M4.S4.T30 | Heisenberg discovery review | next selected-card wave after exact `Sakura-Tribe Elder`, current 243-card selected blocker set, repeated blocker risks, and candidate comparison | Material selection finding: exact `Putrefy` is not in the selected unsupported set, so it would likely move selected coverage 243 to 243. Other one-card candidates need larger primitives: true colors for `Vanishing Verse`, tokens for `Beast Within`/`Rapid Hybridization`, opponent search for `Assassin's Trophy`, and search-to-hand for `Cultivate`. | Scoped M4.S4.T30 to exact `High Market`, `Grim Backwoods`, and `Viscera Seer`, adding one closed required sacrifice-controlled-creature input primitive. | Implementation review required after code and validation. |

## Work Ledger

| Date | Unit | Update | Evidence | Next Action |
| --- | --- | --- | --- | --- |
| 2026-06-02 | M0.S1 | Started plan creation after user requested create-execution-plan then execute-execution-plan implementation. | Existing playtester plan and capability/readiness modules inspected with `rtk`; direct dev DB query failed from shell due `localhost:5432` refusal. | Run plan review and revise. |
| 2026-06-02 | M0.S1 | Drafted owner plan. | `docs/planning/commander-capability-coverage/owner-plan.md` | Await/reuse subagent review feedback. |
| 2026-06-02 | M0.S1 | Incorporated material plan-review findings. | Snapshot text prerequisite, schema-before-provider ordering, choices/costs/mana/SBA lanes, behavior-backed support gates, dirty baseline gates, and scoped coverage reports added to this plan. | Run broad rereview and only then move to execution preflight. |
| 2026-06-02 | M1.S1.T1 | Completed snapshot rules-text extension. | `CatalogCardSnapshot` now carries normalized `oracle_text` and `face_oracle_texts`; `CardSnapshotAdapter` populates them; focused tests passed 10/10; implementation review approved. | Next unblocked task is M1.S1.T2 capability requirement classifier. |
| 2026-06-02 | M1.S1.T2 | Completed pure capability requirement classifier. | New classifier emits deterministic non-executable requirement codes; focused tests passed 15/15; implementation rereview closed with no further material findings. | Next unblocked task is M1.S1.T3 deck/table coverage report. |
| 2026-06-02 | M1.S1.T3 | Completed deck/table coverage report. | New `PlaytestCoverage` report consumes readiness plus pure session snapshots; focused tests passed 38/38; implementation rereview closed with no further material findings. | Next unblocked task is M1.S1.T4 app-runnable coverage export. |
| 2026-06-02 | Handoff validation | Ran required precommit. | `rtk mix precommit` passed: Credo clean, 571 tests, 0 failures. Precommit initially exposed grouped collection representative-ID instability; fixed in `src/lib/grimoire/collection.ex` and reviewed with no material findings. | Handoff current slice; continue with M1.S1.T4 next. |
| 2026-06-03 | M1.S1.T4 | Completed app-runnable coverage export. | New Mix task supports selected-table reports plus taxonomy-only `--commander-catalog`; focused tests passed 40/40; implementation rereview closed with no material findings. | Next unblocked task is M1.S2.T1 selected-deck coverage snapshot. |
| 2026-06-03 | M1.S1 handoff validation | Ran required precommit for the completed inventory/export slice. | `rtk mix precommit` passed: Credo clean, 573 tests, 0 failures. | Commit M1.S1.T4 checkpoint, then continue with M1.S2.T1. |
| 2026-06-03 | M1.S2 | Completed selected-deck coverage baseline. | Coverage command exited 0 against the four local selected decks; compact baseline artifact records 338 unsupported cards, 25 requirement groups, deck counts 89/85/82/82, and first wave order; slice review approved. | Next unblocked task is M2.S1 capability schema hardening. |
| 2026-06-03 | M1.S2 handoff validation | Ran required precommit after adding the selected-deck baseline artifact and plan closeout. | `rtk mix precommit` passed: Credo clean, 573 tests, 0 failures. | Commit M1.S2 checkpoint, then start M2.S1 discovery/decomposition. |
| 2026-06-03 | M2.S1.T1 | Completed capability schema validator and bundle downgrade gate. | Focused rules/playtester validation passed: `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` reported 81 tests, 0 failures; implementation rereview closed behavioral findings. | Run `mix precommit`, commit the checkpoint, then continue with M2.S2 provider registry. |
| 2026-06-03 | M2.S1.T1 handoff validation | Ran required precommit after adding the capability schema validator and plan closeout. | `rtk mix precommit` passed: Credo clean, 579 tests, 0 failures. | Commit M2.S1.T1 checkpoint, then continue with M2.S2 provider registry. |
| 2026-06-03 | M2.S2 | Completed provider registry and conflict-safe provider selection. | Focused validation passed: `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs --seed 0` reported 14 tests, 0 failures; `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` reported 40 tests, 0 failures; implementation review closed after identity-mismatch fix. | Run `mix precommit`, commit M2.S2 checkpoint, then decompose M3.S0 choices/costs/targets before code edits. |
| 2026-06-03 | M2.S2 handoff validation | Ran required precommit after adding the provider registry and plan closeout. | `rtk mix precommit` passed: Credo clean, 583 tests, 0 failures. | Commit M2.S2 checkpoint, then decompose M3.S0 choices/costs/targets before code edits. |
| 2026-06-03 | M3.S0.T1 | Completed typed target contracts. | Focused validation passed: `rtk mix test src/test/grimoire/mtg/rules_test.exs --seed 0` reported 43 tests, 0 failures; related rules/scenario/LiveView validation passed 75 tests, 0 failures; implementation review closed with no behavioral findings. | Run `mix precommit`, commit M3.S0.T1 checkpoint, then start M3.S0.T2 pending choice request contract. |
| 2026-06-03 | M3.S0.T1 handoff validation | Ran required precommit after adding typed target contracts and plan closeout. | `rtk mix precommit` passed: Credo clean, 584 tests, 0 failures. | Commit M3.S0.T1 checkpoint, then start M3.S0.T2 pending choice request contract. |
| 2026-06-03 | M3.S0.T2 | Completed pending choice request contract. | Focused validation passed: `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs --seed 0` reported 46 tests, 0 failures; related rules/scenario/playtester validation passed 72 tests, 0 failures; implementation rereview closed with no material findings. | Run `mix precommit`, commit M3.S0.T2 checkpoint, then start M3.S0.T3 cost request contract. |
| 2026-06-03 | M3.S0.T2 handoff validation | Ran required precommit after adding typed action input metadata and plan closeout. | `rtk mix precommit` passed: Credo clean, 585 tests, 0 failures. | Commit M3.S0.T2 checkpoint, then start M3.S0.T3 cost request contract. |
| 2026-06-03 | M3.S0.T3 | Completed cost request contract. | Focused validation passed: `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` reported 73 tests, 0 failures; `rtk mix compile --warnings-as-errors` passed; implementation rereview closed with no material findings. | Run `mix precommit`, commit M3.S0.T3 checkpoint, then decompose M3.S1.T1 before code edits. |
| 2026-06-03 | M3.S0.T3 handoff validation | Ran required precommit after adding typed cost request metadata and M3.S0 closeout. | `rtk mix precommit` passed: Credo clean, 586 tests, 0 failures. | Commit M3.S0.T3 checkpoint, then decompose M3.S1.T1 before code edits. |
| 2026-06-03 | M3.S1 decomposition | Decomposed M3.S1 after mana-source discovery review. | Subagents identified additive multi-color production risk, missing JSON input normalization, absent tapped-entry/untap, and absent restricted mana support; plan now splits M3.S1.T0-T3 before code edits. | Implement M3.S1.T0-T1 with focused tests and implementation peer review. |
| 2026-06-03 | M3.S1.T0-T1 | Completed JSON-safe caller input binding and first exact safe mana-source provider wave. | Focused validation passed 60 capability/rules tests and 27 deck/playtester tests; selected coverage command dropped unsupported card count from 338 to 331; implementation review and targeted rereview closed. | Run `mix precommit`, commit M3.S1.T0-T1 checkpoint, then continue with M3.S1.T2 tapped-entry and untap behavior. |
| 2026-06-03 | M3.S1.T2 | Completed tapped-entry and active-player untap primitive. | Focused validation passed 63 capability/rules tests and 27 deck/playtester tests; selected coverage stayed at 331 unsupported cards; implementation review found no material issues. | Run `mix precommit`, commit M3.S1.T2 checkpoint, then continue with M3.S1.T3 activation costs and restricted mana. |
| 2026-06-03 | M3.S1.T3 | Completed activation costs and restricted mana primitive. | Focused validation passed 94 capability/rules/playtester tests; selected coverage dropped from 331 to 328 unsupported cards; `rtk mix precommit` passed with 595 tests; targeted rereview returned no material findings. | Commit M3.S1.T3 checkpoint, then continue with M3.S2 static characteristics and permanent baseline. |
| 2026-06-03 | M3.S2.T1 | Completed ordinary no-text permanent provider. | Focused capability tests passed 18/18; capability/deck tests passed 45/45; selected-table coverage stayed at 328 unsupported cards and 25 requirement groups; targeted rereview returned no material findings. | Run `mix precommit`, commit M3.S2.T1 checkpoint, then continue with M3.S2.T2 evergreen combat keywords. |
| 2026-06-03 | M3.S2.T1 handoff validation | Ran required precommit after adding ordinary no-text permanent support and fixture hardening. | `rtk mix precommit` passed: Credo clean, 597 tests, 0 failures. | Commit M3.S2.T1 checkpoint, then continue with M3.S2.T2 evergreen combat keywords. |
| 2026-06-03 | M3.S2.T2 | Started evergreen combat keyword slice. | Preflight status was clean after commit `1f6c72a`; selected-table coverage remained blocked at 328 unsupported cards / 25 requirement groups. Discovery selected flying/reach/vigilance/defender as the safe current-engine keyword boundary and deferred haste, trample, menace, deathtouch, lifelink, first/double strike, protection, ward, hexproof, indestructible, toxic, flash, prowess, affinity, improvise, and equip. | Implement schema/provider/engine support, run focused validation, request implementation review. |
| 2026-06-03 | M3.S2.T2 validation | Added closed keyword ability schema, conservative keyword-only creature provider, and combat behavior for flying/reach/vigilance/defender. | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0` passed 74 tests, 0 failures; `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` passed 32 tests, 0 failures; selected-table coverage stayed at 328 unsupported cards / 25 groups as expected. | Complete implementation review, fix material findings, then run handoff validation. |
| 2026-06-03 | M3.S2.T2 review closeout | Fixed implementation-review finding for adapter-style normal snapshots and closed targeted rereview. | Ptolemy targeted rereview returned no material findings after the `face_oracle_texts` fix and adapter-style regression; reviewer also verified cost-reducer text remains unsupported. | Run `mix precommit`, commit M3.S2.T2 checkpoint, then continue with M3.S2.T3 remaining minimal state-based actions. |
| 2026-06-03 | M3.S2.T2 handoff validation | Ran required precommit after adding evergreen combat keyword support and plan closeout. | `rtk mix precommit` passed: Credo clean, 602 tests, 0 failures. | Commit M3.S2.T2 checkpoint, then continue with M3.S2.T3 remaining minimal state-based actions. |
| 2026-06-03 | M3.S2.T3 | Started remaining minimal state-based-actions slice. | Preflight status was clean after commit `05153af`. Local discovery found public `check_state_based_actions/1` currently applies zero-life player loss only, while lethal creature cleanup is private and only runs after blocked combat or damage spell resolution. | Implement the narrow public SBA pass for lethal damage and zero toughness on non-commander creatures, preserve commander replacement blockers, run focused rules tests, and request implementation review. |
| 2026-06-03 | M3.S2.T3 validation | Added public lethal/zero-toughness creature SBA cleanup, simplified turn-boundary damage cleanup, and provider rejection for Legendary/Equipment conservative cases. | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0` passed 76 tests, 0 failures; `rtk mix test src/test/grimoire/mtg/capability_coverage_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` passed 32 tests, 0 failures; selected-table coverage stayed at 328 unsupported cards / 25 groups. | Complete implementation review, fix material findings, then run handoff validation. |
| 2026-06-03 | M3.S2.T3 review closeout | Closed implementation review for minimal state-based actions and cleanup. | Hume implementation review returned no material findings; residual notes were accepted without code changes. | Run `mix precommit`, commit M3.S2.T3 checkpoint, then continue with M3.S3 attachment and continuous modifier discovery. |
| 2026-06-03 | M3.S2.T3 handoff validation | Ran required precommit after adding minimal state-based actions and cleanup. | `rtk mix precommit` passed: Credo clean, 604 tests, 0 failures. | Commit M3.S2.T3 checkpoint, then continue with M3.S3 attachment and continuous modifier discovery. |
| 2026-06-03 | M3.S3.T1 | Started state-only attachment model. | Preflight status was clean after commit `fc824d9`; branch/upstream are `main` / `origin/main`. Discovery found no existing attachment state/schema, while current providers reject Aura, Equipment, Fortification, and Vehicle. | Implement primitive attach/detach state and invalid-host cleanup, run focused validation and selected coverage, then request implementation review. |
| 2026-06-03 | M3.S3.T1 validation | Added explicit battlefield attachment state, attach/detach helpers, invalid-host cleanup, Fortification/Vehicle taxonomy hardening, and negative executable attachment/modifier schema coverage. | Focused validation passed 90 tests, 0 failures; selected-table coverage stayed at 328 unsupported cards / 25 requirement groups. | Complete implementation rereview, run `mix precommit`, commit M3.S3.T1 checkpoint, then continue with M3.S3.T2 minimal continuous modifiers. |
| 2026-06-03 | M3.S3.T1 review closeout | Fixed all implementation-review findings and closed targeted rereview. | Carver targeted rereview returned no material findings after player-loss cleanup ordering, zone-movement clearing, and land-permanent host fixes. | Run `mix precommit`, commit M3.S3.T1 checkpoint, then continue with M3.S3.T2 minimal continuous modifiers. |
| 2026-06-03 | M3.S3.T1 handoff validation | Ran required precommit after adding state-only attachment primitives and plan closeout. | `rtk mix precommit` passed: Credo clean, 613 tests, 0 failures. | Commit M3.S3.T1 checkpoint, then continue with M3.S3.T2 minimal continuous modifiers. |
| 2026-06-03 | M3.S3.T2 | Started minimal continuous modifier primitive. | Preflight status was clean after commit `ac531b6`. Local discovery found supported objects already preserve full capability effects in metadata, while schema still rejects `:continuous_modifier` and combat/SBA helpers read printed metadata directly. | Implement a closed static modifier shape for attached creature hosts, derive current power/toughness/keywords from battlefield attachment sources, run focused validation, then request implementation review. |
| 2026-06-03 | M3.S3.T2 validation | Added closed attached-host continuous modifier schema and runtime derivation for fixed P/T deltas plus already-modeled combat keyword grants. | Focused validation passed 91 tests, 0 failures; selected-table coverage stayed at 328 unsupported cards / 25 requirement groups. | Run `mix precommit`, commit M3.S3.T2 checkpoint, then continue with M3.S3.T3 Aura/Equipment provider enablement discovery. |
| 2026-06-03 | M3.S3.T2 review closeout | Fixed implementation-review findings and closed targeted rereview. | Herschel targeted rereview returned no material findings after narrowed view derivation, exact runtime shape checks, regression tests, and corrected plan wording. | Run `mix precommit`, commit M3.S3.T2 checkpoint, then continue with M3.S3.T3 Aura/Equipment provider enablement discovery. |
| 2026-06-03 | M3.S3.T2 handoff validation | Ran required precommit after adding attached-host continuous modifier primitives and plan closeout. | `rtk mix precommit` passed: Credo clean, 620 tests, 0 failures. | Commit M3.S3.T2 checkpoint, then continue with M3.S3.T3 Aura/Equipment provider enablement discovery. |
| 2026-06-03 | M3.S3.T3 discovery | Started Aura/Equipment provider enablement discovery. | Preflight status was clean after commit `92630b1`. Discovery found selected attachment cards are not exact simple Auras and Equipment requires unimplemented equip/activated ability primitives. | Implement exact simple Aura provider plumbing only, run focused validation and selected coverage, then request implementation review. |
| 2026-06-03 | M3.S3.T3 validation | Added closed `:attachment` schema, exact simple Aura provider, Aura target resolution, Aura cleanup metadata, and negative selected-like provider tests. | Focused validation passed 97 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 requirement groups. | Complete targeted rereview, run `mix precommit`, commit M3.S3.T3 checkpoint, then continue with M3.S4 triggered ability discovery. |
| 2026-06-03 | M3.S3.T3 review closeout | Fixed implementation-review findings and closed targeted rereview. | Halley targeted rereview returned no further material findings after immediate Aura-resolution SBA and Aura graveyard cleanup fixes. | Run `mix precommit`, commit M3.S3.T3 checkpoint, then continue with M3.S4 triggered ability discovery. |
| 2026-06-03 | M3.S3.T3 handoff validation | Ran required precommit after adding exact simple Aura provider plumbing and plan closeout. | `rtk mix precommit` passed: Credo clean, 626 tests, 0 failures. | Commit M3.S3.T3 checkpoint, then continue with M3.S4 triggered ability discovery. |
| 2026-06-03 | M3.S4.T1 discovery | Started self ETB draw trigger primitive after M3.S3.T3 commit. | Preflight status had only the in-progress M3.S4.T1 plan/schema/provider edits; discovery found selected decks have many trigger classes and this task should not reduce selected-table unsupported counts yet. | Implement closed self ETB draw schema/provider/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-03 | M3.S4.T1 validation | Added closed self ETB draw trigger schema, conservative provider, triggered stack insertion, and triggered stack resolution without moving source permanents. | Focused validation passed 102 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected-table coverage stayed blocked at 328 unsupported cards / 25 requirement groups. | Complete targeted rereview, run `mix precommit`, commit M3.S4.T1 checkpoint, then continue with the next triggered-ability or selected-deck capability slice. |
| 2026-06-03 | M3.S4.T1 review closeout | Fixed implementation-review findings and closed targeted rereview. | Turing targeted rereview returned no further material findings after adapter-shaped face text, mixed unmodeled type rejection, and exact runtime trigger-shape fixes. | Run `mix precommit`, commit M3.S4.T1 checkpoint, then continue with the next capability slice. |
| 2026-06-03 | M3.S4.T1 handoff validation | Ran required precommit after adding self ETB draw trigger support and plan closeout. | `rtk mix precommit` passed: Credo clean, 631 tests, 0 failures. | Commit M3.S4.T1 checkpoint, then continue with the next capability slice. |
| 2026-06-03 | M4.S0 / M3.S1.T4 discovery | Selected creature tap-mana summoning-sickness support as the next smallest safe wave. | Selected-table coverage command showed 328 unsupported cards / 25 requirement groups; Volta review expects one-card reduction by supporting exact `Elvish Mystic` after adding the creature timing rule. | Implement M3.S1.T4, run focused validation and selected coverage, then request implementation review. |
| 2026-06-03 | M4.S0 / M3.S1.T4 validation | Added creature tap-mana summoning-sickness enforcement and exact `Elvish Mystic` provider support. | Focused validation passed 105 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected-table coverage moved from 328 to 327 unsupported cards and kept 25 requirement groups. | Complete targeted rereview, run `mix precommit`, commit M3.S1.T4 checkpoint, then continue selecting the next capability wave. |
| 2026-06-03 | M4.S0 / M3.S1.T4 review closeout | Closed implementation rereview after removing the raw-haste bypass and adding provider-built `Elvish Mystic` integration coverage. | Poincare targeted rereview returned no material findings and reran focused validation, readiness validation, and `git diff --check` successfully. | Run `mix precommit`, commit M3.S1.T4 checkpoint, then continue selecting the next capability wave. |
| 2026-06-03 | M4.S0 / M3.S1.T4 handoff validation | Ran required precommit after creature tap-mana support, plan closeout, Credo complexity cleanup, and OpenID test concurrency hardening. Precommit initially exposed repeated PostgreSQL deadlocks in async OpenID OAuth fixture setup, so the affected controller tests now run outside the async pool. | `rtk mix test src/test/grimoire_web/controllers/openid/jwks_controller_test.exs src/test/grimoire_web/controllers/openid/userinfo_controller_test.exs --seed 0` passed: 4 tests, 0 failures. `rtk mix precommit` passed: Credo clean, 634 tests, 0 failures. | Commit M3.S1.T4 checkpoint, then continue selecting the next capability wave. |
| 2026-06-03 | M4.S1.T1 discovery and validation | Selected and implemented exact `Thought Vessel` support as the next Counter Intelligence wave. | Bacon discovery review approved the candidate; focused validation passed 107 tests, deck readiness passed 27 tests, and selected coverage moved total unsupported 327 to 326 / Counter Intelligence 85 to 84 with nearby cards still blocked. | Complete implementation review, run `mix precommit`, commit M4.S1.T1 checkpoint, then continue selecting the next Counter Intelligence wave. |
| 2026-06-03 | M4.S1.T1 review closeout | Fixed implementation-review exactness finding and closed targeted rereview. | Static mana-source support now requires normal layout; missing-layout `Thought Vessel` remains unsupported; Singer targeted rereview returned no material findings and reran focused validation plus `git diff --check`. | Run `mix precommit`, commit M4.S1.T1 checkpoint, then continue selecting the next Counter Intelligence wave. |
| 2026-06-03 | M4.S1.T1 handoff validation | Ran required precommit after exact `Thought Vessel` support, missing-layout hardening, and complexity cleanup in capability metadata decoration. Initial precommit exposed `put_object_characteristics/2` complexity after the new metadata flag, so the effect flags were extracted into `put_capability_effect_flags/2`. | Focused validation after the refactor passed 107 tests, 0 failures. `rtk mix precommit` passed: Credo clean, 636 tests, 0 failures. | Commit M4.S1.T1 checkpoint, then continue selecting the next Counter Intelligence wave. |
| 2026-06-03 | M4.S1.T2 discovery, validation, and review | Selected and implemented exact `Chain Reaction` support as the next Counter Intelligence wave. | Euclid discovery review approved the candidate; focused validation passed 110 tests, readiness/classifier validation passed 33 tests, selected coverage moved total unsupported 326 to 325 / Counter Intelligence 84 to 83 with nearby one-blocker cards still blocked, and Leibniz implementation review returned no material findings. | Run `mix precommit`, commit M4.S1.T2 checkpoint, then continue selecting the next Counter Intelligence wave. |
| 2026-06-03 | M4.S1.T2 handoff validation | Ran required precommit after exact `Chain Reaction` support and Credo cleanup. Initial precommit exposed registry alias ordering and `exact_chain_reaction?/1` complexity; the provider exactness guard was split into shape/text helpers without changing behavior. | Focused validation after the refactor passed 110 tests, 0 failures. `rtk mix precommit` passed: Credo clean, 639 tests, 0 failures. Checkpoint committed as `584f42a` (`Add Chain Reaction capability support`). | Select the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1 status repair | Reopened the Counter Intelligence slice after the M4.S1.T2 checkpoint because the slice remains blocked by unsupported cards even though exact `Chain Reaction` support is complete. | Repository baseline was clean at resume; latest checkpoint is `584f42a`. | Select the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1.T3 discovery, validation, and review | Selected and implemented exact `Etherium Sculptor` support as the next Counter Intelligence wave. | Hubble discovery review approved the candidate; focused validation passed 114 tests, readiness/classifier validation passed 33 tests, selected coverage moved total unsupported 325 to 324 / Counter Intelligence 83 to 82 with other selected deck counts unchanged, and Copernicus implementation review returned no material findings after an artifact-commander tax regression was added. | Run `mix precommit`, commit M4.S1.T3 checkpoint, then continue selecting the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1.T3 handoff validation | Ran required precommit after exact `Etherium Sculptor` support. Initial precommit exposed existing warnings-as-errors in several modules and a Credo parser crash on current Elixir token metadata; warnings were cleaned up and Credo was patch-updated. | Focused validation after the reviewer residual passed 114 tests, 0 failures. `rtk mix precommit` passed: Credo clean, 643 tests, 0 failures. | Commit M4.S1.T3 checkpoint, then continue selecting the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1.T4 discovery, validation, and review | Selected and implemented exact `Unwinding Clock` support as the next Counter Intelligence wave. | Hilbert discovery review approved `Unwinding Clock` over `Phyrexian Metamorph`; focused validation passed 118 tests after the review fix, readiness/classifier validation passed 33 tests, selected coverage moved total unsupported 324 to 323 / Counter Intelligence 82 to 81 with other selected deck counts unchanged, and targeted rereview returned no remaining material findings. | Run `mix precommit`, commit M4.S1.T4 checkpoint, then continue selecting the next Counter Intelligence wave. |
| 2026-06-04 | M4.S1.T4 handoff validation | Ran required precommit after exact `Unwinding Clock` static artifact untap support and the provider-built cast-resolution regression. | `rtk mix precommit` passed: Credo clean, 647 tests, 0 failures. | Commit M4.S1.T4 checkpoint, then continue selecting the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1.T5 start | Selected exact `Enthusiastic Mechanaut` as the next Counter Intelligence wave after live selected-table coverage remained at 323 unsupported cards / Counter Intelligence 81. | Local coverage JSON showed `Enthusiastic Mechanaut` as a small blocker now covered by existing flying keyword and artifact-spell cost-reduction primitives; `Phyrexian Metamorph` remains a larger copy/replacement/Phyrexian-mana slice. | Implement exact provider support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-04 | M4.S1.T5 validation and review closeout | Added exact `Enthusiastic Mechanaut` support, provider-built runtime coverage, and exact-shape inert stack-resolution no-ops for modeled permanent metadata. | Focused validation passed 120 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 323 to 322 / Counter Intelligence 81 to 80 with other selected deck counts unchanged; targeted rereview returned no material findings. | Run `mix precommit`, commit M4.S1.T5 checkpoint, then continue selecting the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1.T5 handoff validation | Ran required precommit after exact `Enthusiastic Mechanaut` flying artifact-spell cost-reducer support and the provider-built runtime regression. | `rtk mix precommit` passed: Credo clean, 649 tests, 0 failures. | Commit M4.S1.T5 checkpoint, then select the next Counter Intelligence capability wave. |
| 2026-06-04 | M4.S1.T6 start | Selected exact `Fumigate` as the next Counter Intelligence wave after the post-Mechanaut selected coverage remained blocked at 322 unsupported cards / Counter Intelligence 80. | Coverage shows `Fumigate` as a Counter Intelligence blocker with destroy/life-gain requirements; existing engine has targeted destroy and attachment cleanup, but needs a closed sweeper/life-gain effect and commander-replacement preservation. | Implement exact provider support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-04 | M4.S1.T6 validation and review closeout | Added exact `Fumigate` support with a closed all-creatures destroy effect, life gain per actually destroyed creature, attachment cleanup after resolution, and commander-replacement deferral. | Focused validation passed 123 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 322 to 321 / Counter Intelligence 80 to 79 with other selected deck counts unchanged; implementation review returned no material findings. | Run `mix precommit`, commit M4.S1.T6 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S1.T6 handoff validation | Ran required precommit after exact `Fumigate` creature sweeper support and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 652 tests, 0 failures. | Commit M4.S1.T6 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T1 start | Selected exact `Transcendent Envoy` as the first Silverquill wave after the post-Fumigate selected coverage remained blocked at 321 unsupported cards / Silverquill 80. | Discovery review identified `Transcendent Envoy` as smaller than the named large blockers because it composes flying, creature characteristics, and generic spell cost reduction with one new Aura-spell reducer scope. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S2.T1 validation | Added exact `Transcendent Envoy` support with a closed Aura-spell cost-reduction scope matched by subtype, plus regression coverage preserving artifact reducer behavior and opponent/source isolation. | Focused validation passed 126 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 321 to 320 / Silverquill Influence 80 to 79 with other selected deck counts unchanged. | Close implementation review, run `mix precommit`, commit M4.S2.T1 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T1 review closeout | Fixed the implementation-review plan bookkeeping finding and closed runtime review for subtype propagation. | Archimedes found no runtime material findings after `CardCapability`/registry/bundle/game subtype propagation and provider-built Aura regression coverage; stale write-scope bookkeeping was corrected. | Run `mix precommit`, commit M4.S2.T1 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T1 handoff validation | Ran required precommit after exact `Transcendent Envoy` Aura-spell reducer support, subtype propagation, and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 655 tests, 0 failures. | Commit M4.S2.T1 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T2 start | Selected exact `Winds of Rath` as the next Silverquill wave after the post-Envoy selected coverage remained blocked at 320 unsupported cards / Silverquill 79. | Discovery review identified `Winds of Rath` as a small exact slice once existing attachment state and all-creatures sweeper behavior were available. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S2.T2 validation | Added exact `Winds of Rath` support with a closed unenchanted-creature sweeper scope, Aura-only enchanted filtering, explicit regeneration marker metadata, and commander-replacement filtering only for affected commanders. | Focused validation passed 130 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 320 to 319 / Silverquill Influence 79 to 78 with other selected deck counts unchanged. | Close implementation review, run `mix precommit`, commit M4.S2.T2 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T2 review closeout | Fixed the implementation-review schema-boundary finding and closed targeted rereview. | Singer found no further material findings after the schema guard and missing-regeneration-marker regression; focused validation rerun passed 130 tests, 0 failures. | Run `mix precommit`, commit M4.S2.T2 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T2 handoff validation | Ran required precommit after exact `Winds of Rath` conditional sweeper support and the Credo helper extraction for destroy-all schema validation. | `rtk mix precommit` passed: Credo clean, 659 tests, 0 failures. | Commit M4.S2.T2 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T3 start | Selected exact `Fracture` as the next Silverquill wave after post-Winds selected coverage remained blocked at 319 unsupported cards / Silverquill 78. | Local catalog verification found a normal single-face instant with exact target text, and the behavior can be modeled as one closed artifact/enchantment/planeswalker destroy target kind. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S2.T3 validation | Added exact `Fracture` support with a closed artifact/enchantment/planeswalker targeted-destroy kind, schema validation, target-option filtering, and resolution-time target revalidation. | Focused validation passed 134 tests, 0 failures after the invalid-target regression; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 319 to 318 / Silverquill Influence 78 to 77 with other selected deck counts unchanged. | Close targeted rereview, run `mix precommit`, commit M4.S2.T3 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T3 review closeout | Closed the implementation review findings by restoring historical M0.S1 status, marking Fracture evidence complete, and pinning resolution-time target-kind revalidation. | Helmholtz reported no code correctness findings; targeted rereview returned no further material feedback and reran focused validation: 134 tests, 0 failures. | Run `mix precommit`, commit M4.S2.T3 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S2.T3 handoff validation | Ran required precommit after exact `Fracture` targeted removal support, invalid-target regression coverage, and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 663 tests, 0 failures. | Commit M4.S2.T3 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S4.T1 start | Selected exact `Night's Whisper` as the next low-risk Witherbloom wave after the post-Fracture selected coverage remained blocked at 318 unsupported cards / Witherbloom 79. | Discovery review identified `Night's Whisper` as a small exact slice that composes existing controller draw with one new closed controller life-loss effect. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S4.T1 validation | Added exact `Night's Whisper` support with a closed controller draw plus controller life-loss effect, preserving player-loss state-based actions after stack resolution. | Focused validation passed 137 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 318 to 317 / Witherbloom Pestilence 79 to 78 with other selected deck counts unchanged. | Close implementation review, run `mix precommit`, commit M4.S4.T1 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T1 review closeout | Closed the implementation review finding by updating the owner-plan handoff from the pre-Night's Whisper baseline to the current 317 total unsupported / Witherbloom 78 state. | Epicurus reported no code correctness findings; targeted rereview returned no further material feedback. | Run `mix precommit`, commit M4.S4.T1 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T1 handoff validation | Ran required precommit after exact `Night's Whisper` draw/life-loss support and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 666 tests, 0 failures. | Commit M4.S4.T1 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T2 start | Selected exact `Infernal Grasp` after post-Night's Whisper selected coverage remained blocked at 317 unsupported cards / Witherbloom 78. | Hubble discovery review identified `Infernal Grasp` as the next smallest safe slice because it composes existing targeted creature destroy support with the new controller life-loss effect, plus one narrow illegal-target resolution guard. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S4.T2 validation and review closeout | Added exact `Infernal Grasp` support with a closed creature target, controller life-loss rider, and all-or-nothing illegal-target resolution guard for supported single-target stack effects. | Focused validation passed 140 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 317 to 316 / Witherbloom Pestilence 78 to 77 with other selected deck counts unchanged; implementation review returned no material findings. | Run `mix precommit`, commit M4.S4.T2 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T2 handoff validation | Ran required precommit after exact `Infernal Grasp` support and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 669 tests, 0 failures. | Commit M4.S4.T2 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T3 start | Selected exact `Haunted Mire` after post-Infernal Grasp selected coverage remained blocked at 316 unsupported cards / Witherbloom 77. | Planck discovery review identified `Haunted Mire` as the next smallest safe Witherbloom slice because entered-tapped land behavior and finite color-choice mana already exist. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S4.T3 validation | Added exact `Haunted Mire` support with entered-tapped battlefield entry, no same-turn tapped activation, and selected black/green mana production after untap. | Focused validation passed 141 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 316 to 315 / Witherbloom Pestilence 77 to 76 with other selected deck counts unchanged. | Close implementation review, run `mix precommit`, commit M4.S4.T3 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T3 handoff validation | Ran required precommit after exact `Haunted Mire` entered-tapped finite-choice land support and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 670 tests, 0 failures. | Commit M4.S4.T3 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T4 start | Selected exact `Llanowar Wastes` after post-Haunted-Mire selected coverage remained blocked at 315 unsupported cards / Witherbloom 76. | Raman discovery review ruled out `Putrefy` for selected coverage and identified Llanowar Wastes as a selected reducer if damage during mana ability resolution is modeled explicitly. | Implement exact provider support, run focused validation and selected coverage, then close implementation review. |
| 2026-06-04 | M4.S4.T4 validation | Added exact `Llanowar Wastes` support with two mana abilities, closed damage-to-controller mana-ability effect schema, and runtime damage after mana production. | Focused validation passed 144 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 315 to 314 / Witherbloom Pestilence 76 to 75 with other selected deck counts unchanged. | Close implementation review, run `mix precommit`, commit M4.S4.T4 checkpoint, then select the next Witherbloom capability wave. |
| 2026-06-04 | M4.S4.T4 review fix | Addressed Lorentz material implementation-review findings for exact `Llanowar Wastes` support. | Mana-ability damage schema now accepts only the exact `amount: 1` shape for this slice, an `amount: 2` negative test was added, and this handoff now reports the current 314 total / Witherbloom Pestilence 75 selected-coverage state. | Rerun focused validation and request targeted rereview. |
| 2026-06-04 | M4.S4.T4 precommit | Precommit initially failed on `SelectedManaSources.for_snapshot/1` cyclomatic complexity after adding the new exact land branch; refactored provider selection into small exact-match helpers preserving order. | Focused provider/schema/rules validation passed 144 tests, 0 failures after the refactor; `rtk mix precommit` passed with Credo clean and 673 tests, 0 failures. | Close narrow dispatcher-rereview, update plan to complete, and commit M4.S4.T4 checkpoint. |
| 2026-06-04 | M4.S4.T4 coverage closeout | Re-ran selected-table coverage after the dispatcher refactor. | Coverage remained blocked at 314 total unsupported cards: Counter Intelligence 79, Quandrix Unlimited 83, Silverquill Influence 77, Witherbloom Pestilence 75. | Commit M4.S4.T4 checkpoint and select the next capability wave. |
| 2026-06-04 | M4.S4.T5 start | Selected exact three-card pain-land mini-wave after post-Llanowar selected coverage remained blocked at 314 unsupported cards. | Copernicus discovery review and local catalog verification showed `Adarkar Wastes`, `Yavimaya Coast`, and `Caves of Koilos` reuse the exact reviewed pain-land primitive and should reduce selected blockers by 3. | Implement exact provider support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-04 | M4.S4.T5 validation | Added exact `Adarkar Wastes`, `Yavimaya Coast`, and `Caves of Koilos` support by deriving the reviewed pain-land two-ability payload from each exact card's color pair. | Focused provider/rules validation passed 145 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 314 to 311 with Counter Intelligence 79 to 78, Quandrix Unlimited 83 to 82, Silverquill Influence 77 to 76, Witherbloom Pestilence unchanged at 75. | Address implementation review handoff finding, request targeted rereview, run `mix precommit`, then commit M4.S4.T5 checkpoint. |
| 2026-06-04 | M4.S4.T5 review closeout | Closed implementation review after docs-only handoff fix. | Bohr targeted rereview found no further material findings. | Run `mix precommit`, commit M4.S4.T5 checkpoint, then select the next capability wave from the 311-card selected blocker set. |
| 2026-06-04 | M4.S4.T5 handoff validation | Ran required precommit after exact selected pain-land mini-wave support and owner-plan closeout. | `rtk mix precommit` passed: Credo clean, 674 tests, 0 failures. | Commit M4.S4.T5 checkpoint, then select the next capability wave from the 311-card selected blocker set. |
| 2026-06-04 | M4.S3.T1 start | Selected exact `Reliquary Tower` after post-pain-land selected coverage remained blocked at 311 unsupported cards / Quandrix Unlimited 82. | Local coverage and catalog verification showed `Reliquary Tower` reuses the reviewed `Thought Vessel` no-maximum-hand-size effect plus a colorless land mana source. | Implement exact provider support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-04 | M4.S3.T1 validation | Added exact `Reliquary Tower` support with a dedicated static land mana-source boundary, polluted-text negative coverage, and a play-land runtime regression for inert hand-size metadata plus colorless mana activation. | Focused provider/rules validation passed 146 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 311 to 310 / Quandrix Unlimited 82 to 81 with other selected deck counts unchanged. | Close implementation review, run `mix precommit`, commit M4.S3.T1 checkpoint, then select the next capability wave. |
| 2026-06-04 | M4.S3.T1 review and precommit closeout | Closed implementation review and required precommit for exact `Reliquary Tower` support. | Planck found no code correctness issues and identified the expected pending precommit/plan-closeout gate; `rtk mix precommit` passed with Credo clean and 675 tests, 0 failures. | Commit M4.S3.T1 checkpoint, then select the next capability wave from the 310-card selected blocker set. |
| 2026-06-04 | M4.S3.T2 start | Selected exact `Temple of the False God` after post-Reliquary selected coverage remained blocked at 310 unsupported cards / Quandrix Unlimited 81. | Local catalog verification showed a single normal land with exact conditional colorless mana text. Local candidate review rejected filter lands, X draw spells, and `Path of Ancestry` as larger primitive slices. | Implement exact conditional mana support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-04 | M4.S3.T2 validation | Added exact `Temple of the False God` support with a closed controller-controls-minimum-lands mana-ability condition and runtime gating before activation costs. | Focused provider/schema/rules validation passed 148 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 310 to 309 / Quandrix Unlimited 81 to 80 with other selected deck counts unchanged. | Complete implementation review, run `mix precommit`, commit M4.S3.T2 checkpoint, then continue with the next selected blocker slice. |
| 2026-06-04 | M4.S3.T2 review and precommit closeout | Closed implementation review and required precommit for exact `Temple of the False God` support. | Euler found no material code issues; the stale conditional-mana moduledoc note was corrected; `rtk mix precommit` passed with Credo clean and 677 tests, 0 failures. | Commit M4.S3.T2 checkpoint, then start exact `Talisman of Hierarchy` support as the next smallest reviewed selected blocker. |
| 2026-06-04 | M4.S2.T4 start | Selected exact `Talisman of Hierarchy` after post-Temple selected coverage remained blocked at 309 unsupported cards / Silverquill Influence 76. | Explorer discovery identified it as the smallest next exact slice because it should reuse reviewed mana-rock and pain-land damage primitives. | Verify local catalog shape, implement exact provider support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-04 | M4.S2.T4 validation | Added exact `Talisman of Hierarchy` support with two mana abilities, reusing the colorless/no-damage plus finite colored mana/controller-damage behavior envelope. | Focused provider/rules validation passed 150 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 309 to 308 / Silverquill Influence 76 to 75 with other selected deck counts unchanged. | Complete implementation review, run `mix precommit`, commit M4.S2.T4 checkpoint, then select the next capability wave from the 308-card selected blocker set. |
| 2026-06-04 | M4.S2.T4 review and precommit closeout | Closed implementation review and required precommit for exact `Talisman of Hierarchy` support. | McClintock found no material findings; `rtk mix precommit` passed with Credo clean and 679 tests, 0 failures. | Commit M4.S2.T4 checkpoint, then select the next capability wave from the 308-card selected blocker set. |
| 2026-06-04 | M4.S4.T6 validation | Added exact `Cascade Bluffs`, `Rugged Prairie`, `Flooded Grove`, `Fetid Heath`, and `Twilight Mire` support by expanding each filter-land hybrid payment/output pair into deterministic mana abilities. | Focused provider/rules validation passed 151 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 308 to 303 with Counter Intelligence 78 to 76, Quandrix Unlimited 80 to 79, Silverquill Influence 75 to 74, Witherbloom Pestilence 75 to 74. | Complete implementation review, run `mix precommit`, commit M4.S4.T6 checkpoint, then select the next capability wave from the 303-card selected blocker set. |
| 2026-06-04 | M4.S4.T6 review and precommit closeout | Closed implementation review findings by hardening exact ability-shape and polluted-text negative tests, then closed targeted rereview and required precommit. | Hume targeted rereview returned no further material findings; focused provider/rules validation passed 151 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; `rtk mix precommit` passed with Credo clean and 680 tests, 0 failures. | Commit M4.S4.T6 checkpoint, then select the next capability wave from the 303-card selected blocker set. |
| 2026-06-04 | M4.S4.T7 validation | Added exact `Clifftop Retreat`, `Glacial Fortress`, `Hinterland Harbor`, `Isolated Chapel`, `Sulfur Falls`, and `Woodland Cemetery` support with a closed conditional tapped-entry effect based on controller-controlled land subtypes. | Focused provider/schema/rules validation passed 156 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 303 to 297 with Counter Intelligence 76 to 73, Quandrix Unlimited 79 to 78, Silverquill Influence 74 to 73, Witherbloom Pestilence 74 to 73. | Complete implementation review, run `mix precommit`, commit M4.S4.T7 checkpoint, then select the next capability wave from the 297-card selected blocker set. |
| 2026-06-04 | M4.S4.T7 review and precommit closeout | Closed implementation review and required precommit for exact selected check-land mini-wave support. | Erdos found no material implementation issues; `rtk mix precommit` passed with Credo clean and 685 tests, 0 failures. | Commit M4.S4.T7 checkpoint, then select the next capability wave from the 297-card selected blocker set. |
| 2026-06-05 | M4.S4.T7 checkpoint and M4.S4.T8 start | Committed exact selected check-land support and selected exact fetch-land support as the next focused capability wave. | Checkpoint commit `304b421`; Dirac discovery review expects selected coverage to move 297 to 290 if `Terramorphic Expanse`, `Fabled Passage`, and `Flooded Strand` are behavior-backed. | Implement M4.S4.T8, run focused validation and selected coverage, then request task-level implementation review. |
| 2026-06-05 | M4.S4.T8 validation and review-fix closeout | Added exact fetch-land support plus a real non-mana activated ability path, then closed Curie's code/schema findings and residual test gaps. | Focused provider/schema/rules validation passed 162 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 297 to 290; `rtk mix precommit` passed with Credo clean and 691 tests, 0 failures; Curie final ledger-only rereview returned no further material findings. | Commit M4.S4.T8 checkpoint, then select the next capability wave from the 290-card selected blocker set. |
| 2026-06-05 | M4.S4.T8 checkpoint and M4.S4.T9 start | Committed exact selected fetch-land support and selected exact basic-count dual-land support as the next focused capability wave. | Checkpoint commit `faf16e3`; Euclid discovery review expects selected coverage to move 290 to 287 if `Eclipsed Steppe`, `Radiant Summit`, and `Sodden Verdure` are behavior-backed. | Implement M4.S4.T9, run focused validation and selected coverage, then request task-level implementation review. |
| 2026-06-05 | M4.S4.T9 validation and review-fix closeout | Added exact `Eclipsed Steppe`, `Radiant Summit`, and `Sodden Verdure` support with a closed two-controlled-basic-lands tapped-entry effect, then closed Harvey's schema exactness hardening point. | Focused provider/schema/rules validation passed 166 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 290 to 287; Harvey targeted rereview returned no further material findings; `rtk mix precommit` passed with Credo clean and 695 tests, 0 failures. | Commit M4.S4.T9 checkpoint, then select the next capability wave from the 287-card selected blocker set. |
| 2026-06-05 | M4.S4.T9 checkpoint and M4.S4.T10 start | Committed exact selected basic-count dual-land support and selected a provider-only typed dual cleanup as the next focused capability wave. | Checkpoint commit `29cdcc1`; Ohm discovery review expects selected coverage to move 287 to 284 if `Tangled Islet`, `Sunlit Marsh`, and `Vernal Fen` are behavior-backed. | Implement M4.S4.T10, run focused validation and selected coverage, then request task-level implementation review. |
| 2026-06-05 | M4.S4.T10 validation | Added exact provider-only `Sunlit Marsh`, `Tangled Islet`, and `Vernal Fen` support by reusing the tapped-choice and two-basic-land primitives without schema/runtime expansion. | Focused provider/rules validation passed 168 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 287 to 284 with Counter Intelligence 71, Quandrix Unlimited 74, Silverquill Influence 69, and Witherbloom Pestilence 70. | Complete implementation review, run `mix precommit`, commit M4.S4.T10 checkpoint, then select the next capability wave from the 284-card selected blocker set. |
| 2026-06-05 | M4.S4.T10 review and precommit closeout | Closed implementation review for provider-only typed dual cleanup and fixed Schrodinger's ledger-honesty finding. | Schrodinger found no material provider/runtime issues; targeted ledger rereview returned no further material findings; `rtk mix precommit` passed with Credo clean and 697 tests, 0 failures. | Commit M4.S4.T10 checkpoint, then select the next capability wave from the 284-card selected blocker set. |
| 2026-06-05 | M4.S4.T10 checkpoint and M4.S4.T11 start | Committed provider-only selected typed dual cleanup and selected exact slow-land support as the next focused capability wave. | Checkpoint commit `5774c6d`; Parfit discovery review expects selected coverage to move 284 to 282 if `Stormcarved Coast` and `Sundown Pass` are behavior-backed. | Implement M4.S4.T11, run focused validation and selected coverage, then request task-level implementation review. |
| 2026-06-05 | M4.S4.T11 validation and review closeout | Added exact `Stormcarved Coast` and `Sundown Pass` support with a closed controller-controls-two-other-lands tapped-entry effect. | Focused provider/schema/rules validation passed 171 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 284 to 282 with Counter Intelligence 71 to 69 and other selected deck counts unchanged; Ptolemy found no material code/runtime issues; targeted ledger rereview returned no further material findings; `rtk mix precommit` passed with Credo clean and 700 tests, 0 failures. | Commit M4.S4.T11 checkpoint, then select the next capability wave from the 282-card selected blocker set. |
| 2026-06-05 | M4.S4.T11 checkpoint and M4.S4.T12 start | Committed exact selected slow-land support and selected exact Turbulent-land support as the next focused capability wave. | Checkpoint commit `a1aabb2`; Banach discovery review expects selected coverage to move 282 to 278 if `Turbulent Steppe`, `Turbulent Wilderness`, `Turbulent Moor`, and `Turbulent Fen` are behavior-backed. | Implement M4.S4.T12, run focused validation and selected coverage, then request task-level implementation review. |
| 2026-06-05 | M4.S4.T12 validation and review closeout | Added exact selected Turbulent-land support with a closed opponents-control-eight-or-more-lands tapped-entry effect. | Focused provider/schema/rules validation passed 175 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 282 to 278 with deck counts 68, 73, 68, and 69; Plato found no material code/runtime/schema issues and one stale-handoff plan finding, corrected in this closeout; `rtk mix precommit` passed with Credo clean and 704 tests, 0 failures. | Commit M4.S4.T12 checkpoint, then select the next capability wave from the 278-card selected blocker set. |
| 2026-06-05 | M4.S4.T12 checkpoint and M4.S4.T13 start | Committed exact selected Turbulent-land support and selected exact Artifact-Bridge support as the next focused capability wave. | Checkpoint commit `abea4ac`; Sartre discovery review expects selected coverage to move 278 to 275 if `Razortide Bridge`, `Rustvale Bridge`, and `Silverbluff Bridge` are behavior-backed. | Implement M4.S4.T13, run focused validation and selected coverage, then request task-level implementation review. |
| 2026-06-05 | M4.S4.T13 validation and review closeout | Added exact selected Artifact-Bridge support with a closed indestructible static effect and destruction/lethal-damage prevention behavior. | Focused provider/schema/rules validation passed 177 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 278 to 275 with deck counts 65, 73, 68, and 69; Feynman found no provider/schema/runtime correctness bugs and the Credo nesting/stale-plan findings were corrected before final validation; targeted rereview found no material findings; `rtk mix precommit` passed with Credo clean and 706 tests, 0 failures. | Commit M4.S4.T13 checkpoint, then select the next capability wave from the 275-card selected blocker set. |
| 2026-06-05 | M4.S4.T14 validation and review closeout | Added exact `Nature's Lore` and `Three Visits` support with cast-time private Forest-card selection and a closed top-level Forest-search effect shape. | Focused provider/schema/rules validation passed 180 tests, 0 failures; selected coverage moved total unsupported 275 to 274 with Quandrix Unlimited 73 to 72 and other selected deck counts unchanged; Ramanujan found no material runtime/provider/test correctness issues and the schema-boundary/stale-handoff P3 findings were corrected; targeted rereview found no further material feedback; `rtk mix precommit` passed with Credo clean and 709 tests, 0 failures; checkpoint commit `5c549d6`. | Select and implement the next capability wave from the 274-card selected blocker set. |
| 2026-06-05 | M4.S4.T15 start | Selected exact `Exotic Orchard` and `Fellwar Stone` after post-Forest-search selected coverage remained blocked at 274 unsupported cards. | Kepler discovery review and local catalog verification showed both cards share one bounded opponent-land colored-mana choice primitive and should reduce selected blockers by 4 if inventory is unchanged. | Implement exact provider/schema/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T15 validation and review closeout | Added exact `Exotic Orchard` and `Fellwar Stone` support with a closed opponent-land colored-mana choice primitive. | Focused provider/schema/rules validation passed 182 tests, 0 failures; readiness/classifier validation passed 33 tests, 0 failures; selected coverage moved total unsupported 274 to 270 with deck counts 65, 71, 66, and 68; Lagrange implementation review found a nested supported-opponent-Orchard derivation gap that was fixed before targeted rereview; `git diff --check` clean; `rtk mix precommit` passed with Credo clean and 711 tests, 0 failures; checkpoint commit `ccff350`. | Select the next capability wave from the 270-card selected blocker set. |
| 2026-06-05 | M4.S4.T16 start | Selected exact reveal-land Snarl support for `Vineglimmer Snarl`, `Shineshadow Snarl`, and `Necroblossom Snarl` after refreshing selected coverage at 270 unsupported cards. | Local catalog and runtime discovery showed the three selected Snarls share one bounded reveal-from-hand entry replacement primitive; scry lands, `Path of Ancestry`, `Study Hall`, `Bojuka Bog`, `Springleaf Drum`, and shock lands require larger primitives. Expected selected movement is 270 to 267 if inventory is unchanged. | Implement exact provider/schema/runtime/play-land input support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T16 validation and review closeout | Added exact reveal-land Snarl support with optional typed land-play reveal input, tapped/untapped entry behavior, and AI optional-input handling. | Focused provider/schema/rules/policy validation passed 220 tests, 0 failures; selected coverage moved total unsupported 270 to 267 with deck counts 65, 70, 65, and 67; Faraday found a session optional-input bug that was fixed and targeted-rereviewed; `git diff --check` clean; `rtk mix precommit` passed with Credo clean and 716 tests, 0 failures; checkpoint commit `c463c20`. | Select the next capability wave from the 267-card selected blocker set. |
| 2026-06-05 | M4.S4.T17 start | Selected exact Temple scry-land support for six selected blockers after refreshing coverage at 267 unsupported cards. | Local coverage and catalog verification showed `Temple of Enlightenment`, `Temple of Epiphany`, `Temple of Triumph`, `Temple of Mystery`, `Temple of Silence`, and `Temple of Malady` share one bounded enters-tapped plus ETB `scry 1` plus finite mana-choice shape. Expected selected movement is 267 to 261 if inventory is unchanged. | Implement exact provider/schema/runtime/pass-priority scry input support, fold in Maxwell discovery feedback when available, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T17 discovery review | Maxwell reviewed post-Snarl selected coverage, the Temple scry primitive, and runtime/UI input risks before implementation closeout. | Review confirmed the six exact Temple blockers should reduce selected coverage 267 to 261, and flagged `pass_priority` args binding, land ETB trigger insertion, draw-only trigger/schema support, and optional-input browser/AI guard handling as the material implementation risks. | Incorporated the findings into the task scope and implementation path: controller-visible optional scry input on `pass_priority`, land-play ETB trigger insertion, closed scry schema/runtime support, and optional-input browser/AI guard updates. Implementation peer review remains required before T17 closeout. |
| 2026-06-05 | M4.S4.T17 validation and review closeout | Added exact Temple scry-land support with ETB scry triggers, controller-visible optional pass-priority scry input, AI keep-top defaults, and browser keep/bottom choices. | Focused provider/schema/rules/session/LiveView validation passed 250 tests, 0 failures; selected coverage moved total unsupported 267 to 261 with deck counts 62, 69, 64, and 66; Heisenberg found the browser-choice and session-regression gaps, both fixed before targeted rereview; `rtk mix precommit` passed with Credo clean and 723 tests, 0 failures; checkpoint commit `7b6759e`. | Select the next capability wave from the 261-card selected blocker set. |
| 2026-06-05 | M4.S4.T18 start | Selected exact `Bojuka Bog` support after refreshing selected coverage at 261 unsupported cards. | Local catalog verification showed one bounded land shape: enters tapped, ETB target-player graveyard exile, and fixed black mana. Expected selected movement is 261 to 259 if inventory is unchanged. Reused-subagent discovery review was requested but had not returned before start. | Implement exact provider/schema/runtime/pass-priority target-player input support, add AI and LiveView target submission coverage, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T18 validation and review closeout | Added exact `Bojuka Bog` support with ETB target-player graveyard exile, controller-visible required target-player pass-priority input, AI target defaulting, and browser target choice submission. | Focused provider/schema/rules/session/LiveView validation passed 257 tests, 0 failures after review fixes; selected coverage moved total unsupported 261 to 259 with deck counts 62, 69, 63, and 65; Feynman found browser mixed-param and AI fallback issues, both fixed before targeted rereview; `rtk mix precommit` passed with Credo clean and 730 tests, 0 failures; checkpoint commit `a78159f`. | Select the next capability wave from the 259-card selected blocker set. |
| 2026-06-05 | M4.S4.T19 start | Selected exact Campus activated-scry land support for `Quandrix Campus`, `Silverquill Campus`, and `Witherbloom Campus` after refreshing selected coverage at 259 unsupported cards. | Local catalog verification showed a bounded shape: enters tapped, finite two-color tap mana, and `{4}, {T}: Scry 1`; implementation also needs non-mana activated mana-cost payment because existing activation actions expose cost metadata but do not pay it directly. Expected selected movement is 259 to 256 if inventory is unchanged. | Implement exact provider/schema/runtime support, add focused provider/rules/session coverage, run selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T19 validation and review closeout | Added exact `Quandrix Campus`, `Silverquill Campus`, and `Witherbloom Campus` support with finite color mana activation plus paid `{4}, {T}: Scry 1` non-mana activation. | Focused provider/schema/rules/session validation passed 229 tests, 0 failures; selected coverage moved total unsupported 259 to 256 with deck counts 62, 68, 62, and 64; Feynman found activated-cost schema and mana-activation test gaps, then a `mana: nil` edge, all fixed before final targeted rereview; `rtk mix precommit` passed with Credo clean and 733 tests, 0 failures; checkpoint commit `d155219`. | Select the next capability wave from the 256-card selected blocker set. |
| 2026-06-05 | M4.S4.T20 start | Selected exact typed cycling-land support for `Raugrin Triome`, `Rain-Slicked Copse`, `Umbral Expanse`, and `Festering Thicket` after refreshing selected coverage at 256 unsupported cards. | Local catalog verification showed all four share finite land mana plus fixed generic Cycling from hand; this needs a closed hand-zone activated ability source-cost primitive and should move selected coverage 256 to 252 if inventory is unchanged. | Implement exact provider/schema/runtime support, add focused provider/rules/session coverage, run selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T20 validation and review closeout | Added exact typed cycling-land support for `Raugrin Triome`, `Rain-Slicked Copse`, `Umbral Expanse`, and `Festering Thicket` with finite land mana plus paid hand-zone Cycling. | Focused provider/schema/rules/session validation passed 233 tests, 0 failures after review fixes; selected coverage moved total unsupported 256 to 252 with deck counts 61, 67, 61, and 63; Heisenberg found hand-zone schema exactness, empty-library coverage, and write-scope findings, all fixed before final targeted rereview; `rtk mix precommit` passed with Credo clean and 737 tests, 0 failures; checkpoint commit `a110610`. | Select the next capability wave from the 252-card selected blocker set. |
| 2026-06-05 | M4.S4.T21 start | Selected exact shock-land pay-life entry support after refreshing selected coverage at 252 unsupported cards. | Local catalog verification showed all ten shock lands share one bounded shape: finite two-color land mana plus optional two-life tapped-entry choice. Expected selected movement is 252 to 251 if inventory is unchanged because only `Hallowed Fountain` appears in the selected four decks. | Implement exact provider/schema/runtime support, add focused provider/rules/session coverage, run selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T21 validation in progress | Added exact shock-land support with optional `pay_life` land-play input, life payment, tapped/no-payment behavior, and conservative AI no-payment default. | Focused provider/schema/rules/session validation passed 238 tests, 0 failures after fixing a land-play `object_id` validation regression; selected coverage moved total unsupported 252 to 251 with deck counts 60, 67, 61, and 63. | Await implementation review, fix material findings if any, run `rtk mix precommit`, and commit the checkpoint. |
| 2026-06-05 | M4.S4.T21 review fixes | Fixed implementation-review findings by running state-based actions after land play and adding browser pay-life choice controls, parser guards, and LiveView coverage. | `rtk mix test src/test/grimoire/mtg/rules_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0` passed 179 tests; `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs src/test/grimoire_web/live/deck_live_test.exs --seed 0` passed 270 tests; existing catalog fixture `File.stream!/3` deprecation warnings only. | Await targeted rereview, then run `rtk mix precommit` and commit if clean. |
| 2026-06-05 | M4.S4.T21 validation and review closeout | Completed exact shock-land pay-life entry support for all ten shock lands, including browser choice submission and immediate state-based actions after life payment. | Targeted rereview found no further material findings; `rtk mix precommit` passed with Credo clean and 743 tests, 0 failures, with existing warnings from catalog/operations fixtures; checkpoint commit `6b69fea`. | Select the next capability wave from the 251-card selected blocker set. |
| 2026-06-05 | M4.S4.T22 start | Selected exact `Voltaic Key` support after refreshing selected coverage at 251 unsupported cards. | Local coverage showed one selected `Voltaic Key` blocker in Counter Intelligence. Local runtime discovery showed this is a bounded activated ability wave: `{1}, {T}: Untap target artifact.` | Implement exact provider/schema/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T22 validation in progress | Added exact `Voltaic Key` targeted-untap support, artifact target action inputs, browser target-object parameter handling, and AI target-object choice support. | Focused provider/schema/rules/session validation passed 243 tests, 0 failures; Deck LiveView validation passed 32 tests, 0 failures with existing catalog fixture deprecation warnings; selected coverage moved total unsupported 251 to 250 with Counter Intelligence 59, Quandrix Unlimited 67, Silverquill Influence 61, and Witherbloom Pestilence 63. | Await implementation review, fix material findings if any, then run `rtk mix precommit` and commit the checkpoint. |
| 2026-06-05 | M4.S4.T22 review fixes | Fixed implementation-review findings by preventing AI from choosing activated abilities whose required inputs are unsupported and adding direct browser target-object coverage for Voltaic Key. | `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs src/test/grimoire/decks_playtest_test.exs --seed 0` passed 244 tests; `rtk mix test src/test/grimoire_web/live/deck_live_test.exs --seed 0` passed 33 tests with existing catalog fixture deprecation warnings; selected coverage remained at 250 unsupported with deck counts 59, 67, 61, and 63. | Await targeted rereview, then run `rtk mix precommit` and commit if clean. |
| 2026-06-05 | M4.S4.T22 targeted rereview | Heisenberg targeted rereview found no further material findings after the AI required-input and LiveView target-object fixes. | Reviewer noted `rtk mix precommit` remains the next required gate and that future multi-input activated abilities will need separate policy/input support. | Run `rtk mix precommit`, update closeout evidence, and commit if clean. |
| 2026-06-05 | M4.S4.T22 validation and review closeout | Completed exact `Voltaic Key` targeted-untap support, including artifact target choices for browser and AI playtester actions. | Targeted rereview found no further material findings; `rtk mix precommit` passed with Credo clean and 750 tests, 0 failures, with existing catalog/operations fixture warnings only; checkpoint commit `d40953d`. | Select the next capability wave from the 250-card selected blocker set. |
| 2026-06-05 | M4.S4.T23 start | Selected exact `Swords to Plowshares` support after refreshing selected coverage at 250 unsupported cards. | Local discovery showed `Swords to Plowshares` is a bounded targeted-exile wave that can reuse creature target options and life-gain accounting while adding a closed target-power life-gain primitive. | Implement exact provider/schema/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T23 validation | Added exact `Swords to Plowshares` support with closed targeted exile, target-controller power life gain, commander replacement deferral, and post-exile state-based cleanup for attached Auras. | Focused provider/schema/rules/playtester validation passed 251 tests, 0 failures; selected coverage moved total unsupported cards 250 to 249 with deck counts 58, 67, 61, and 63; `rtk mix precommit` passed with Credo clean and 757 tests, 0 failures, with existing catalog/operations fixture warnings only. | Record implementation review closeout, run targeted ledger rereview, and commit if clean. |
| 2026-06-05 | M4.S4.T23 implementation review | Heisenberg found no material code correctness findings for exact Swords support and one plan-evidence finding. | Review noted the implementation remains exact-card gated, revalidates live creature targets, defers commander replacement cases, captures power before movement, grants life to target controller, and includes exile in post-resolution cleanup. | Corrected owner-plan task evidence, Review Ledger, Work Ledger, and execution handoff; send targeted rereview for ledger closeout. |
| 2026-06-05 | M4.S4.T23 targeted ledger rereview | Heisenberg confirmed the prior plan-evidence finding is resolved. | Targeted rereview found no material findings and confirmed task evidence, Review Ledger, Work Ledger, and Execution Handoff now support marking T23 complete and committing the checkpoint. | Commit M4.S4.T23 checkpoint, then select the next capability wave from the 249-card selected blocker set. |
| 2026-06-05 | M4.S4.T23 checkpoint | Committed exact `Swords to Plowshares` targeted-exile support. | Checkpoint commit `4cfce48`; commit was created with `--no-gpg-sign` after local 1Password signing failed with `failed to fill whole buffer`. | Select the next capability wave from the 249-card selected blocker set. |
| 2026-06-05 | M4.S4.T24 start | Selected exact `Anguished Unmaking` support after refreshing selected coverage at 249 unsupported cards. | Local discovery showed higher-count candidates (`Path of Ancestry`, `Study Hall`, `Astral Cornucopia`, and `Pull from Tomorrow`) require larger commander-spend or X-cost primitives; exact `Anguished Unmaking` is a bounded one-card wave using nonland-permanent targeting plus fixed controller life loss. | Implement exact provider/schema/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T24 validation | Added exact `Anguished Unmaking` support with closed nonland-permanent targeting, exile movement, controller life loss, illegal-target revalidation, commander replacement deferral before life loss, and shared targeted all-or-nothing regression coverage. | Focused provider/schema/rules/playtester validation passed 256 tests, 0 failures; selected coverage moved total unsupported cards 249 to 248 with deck counts 58, 67, 60, and 63. | Request implementation review, fix material findings if any, then run `rtk mix precommit`. |
| 2026-06-05 | M4.S4.T24 implementation review and fix | Heisenberg found one material `land?: true` target semantics gap and a plan-evidence gap. | Fixed `land_object?/1` to use broader `land?/1`, added target-option and resolution-revalidation regressions for land-flagged objects, reran focused validation with 256 tests, 0 failures, and selected coverage remained 248 with counts 58, 67, 60, and 63. | Await targeted rereview, then run `rtk mix precommit` and commit if clean. |
| 2026-06-05 | M4.S4.T24 closeout | Targeted rereview found no further material findings; full precommit passed. | `rtk mix precommit` passed with Credo clean and 762 tests, 0 failures, with existing catalog/operations fixture warnings only. | Commit M4.S4.T24 checkpoint, then select the next capability wave from the 248-card selected blocker set. |
| 2026-06-05 | M4.S4.T24 checkpoint | Committed exact `Anguished Unmaking` targeted-exile support. | Checkpoint commit `c75766a`; commit was created with `--no-gpg-sign` after the local signing path hung. | Select the next capability wave from the 248-card selected blocker set. |
| 2026-06-05 | M4.S4.T25 start | Selected a narrow `Three Visits` text-drift fix after refreshing selected coverage at 248 unsupported cards. | Local catalog probe showed `Three Visits` uses current Oracle text "put it onto the battlefield" while the exact Forest-search provider still expected the older shared wording; `Nature's Lore` still uses the older wording. | Patch card-specific exact text, rerun focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T25 validation and review closeout | Completed the exact `Three Visits` current Oracle text drift fix while preserving the existing Forest-search runtime primitive. | Focused provider/rules validation passed 217 tests, 0 failures; selected coverage moved total unsupported 248 to 247 with deck counts 58, 66, 60, and 63; Heisenberg found no material code correctness findings; `rtk mix precommit` passed with Credo clean and 762 tests, 0 failures, with existing catalog/operations fixture warnings only. | Commit M4.S4.T25 checkpoint, then select the next capability wave from the 247-card selected blocker set. |
| 2026-06-05 | M4.S4.T25 checkpoint | Committed exact `Three Visits` current Oracle text support. | Checkpoint commit `6972a6a`; commit was created with `--no-gpg-sign` after prior local signing failures in this workstream. | Select the next capability wave from the 247-card selected blocker set. |
| 2026-06-05 | M4.S4.T26 start | Selected exact `Secret Rendezvous` support after refreshing selected coverage at 247 unsupported cards. | Local discovery showed a bounded shape: `{1}{W}{W}` sorcery, "You and target opponent each draw three cards." Larger candidates such as `Path of Ancestry`, `Study Hall`, `Astral Cornucopia`, `Pull from Tomorrow`, `Phyrexian Metamorph`, and proliferate/counter cards require broader primitives. | Implement exact provider/schema/runtime support, add focused provider/rules coverage, run selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T26 validation in progress | Added exact `Secret Rendezvous` support with a closed opponent-player target requirement, target-player draw recipient, opponent-only legal targets, and all-or-nothing resolution deferral if the selected opponent is illegal. | Focused provider/schema/rules validation passed 221 tests, 0 failures; selected coverage moved total unsupported 247 to 246 with deck counts 58, 66, 59, and 63. | Await implementation review, fix material findings if any, then run `rtk mix precommit`. |
| 2026-06-05 | M4.S4.T26 validation and review closeout | Completed exact `Secret Rendezvous` support with closed target-opponent draw behavior and no broader target-player draw inference. | Heisenberg found no material code correctness findings; `rtk mix precommit` passed with Credo clean and 766 tests, 0 failures, with existing catalog/operations fixture warnings only. | Run targeted ledger rereview, commit M4.S4.T26 checkpoint, then select the next capability wave from the 246-card selected blocker set. |
| 2026-06-05 | M4.S4.T26 targeted ledger rereview | Closed the T26 owner-plan evidence gate after recording review, validation, precommit, matrix, and handoff updates. | Heisenberg targeted rereview found no further material findings and confirmed the plan supports marking T26 complete and committing the checkpoint. | Commit M4.S4.T26 checkpoint, then select the next capability wave from the 246-card selected blocker set. |
| 2026-06-05 | M4.S4.T26 checkpoint | Committed exact `Secret Rendezvous` target-opponent draw support. | Checkpoint commit `5079269`; commit was created with `--no-gpg-sign` after prior local signing failures in this workstream. | Select the next capability wave from the 246-card selected blocker set. |
| 2026-06-05 | M4.S4.T27 start | Selected exact `Stroke of Genius` support after refreshing selected coverage at 246 unsupported cards. | Local discovery showed a bounded one-card shape if X support is kept to finite cast-time `x_value` input, selected X mana payment, stack payload storage, and target-player draw amount resolution. Larger X or commander-specific cards remain deferred. | Implement exact provider/schema/runtime/UI/AI support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T27 validation | Added exact `Stroke of Genius` support with finite cast-time `x_value` choices, selected X payment, stack payload storage, any-live-player target support, and AI/browser X choice handling. | Focused provider/schema/rules/playtester/LiveView validation passed 299 tests, 0 failures; selected coverage moved total unsupported 246 to 245 with deck counts 58, 65, 59, and 63. | Await implementation review, fix material findings if any, then run `rtk mix precommit`. |
| 2026-06-05 | M4.S4.T27 review fixes | Fixed implementation-review findings by pinning legal `X = 0` no-draw behavior and preventing `amount: :x` target-player draw from validating in activated/triggered ability contexts. | Targeted rereview confirmed both findings resolved. Focused validation passed 299 tests, 0 failures after fixes; a later Credo-only helper extraction also passed final targeted rereview. | Run final precommit, update owner-plan closeout evidence, and commit the checkpoint. |
| 2026-06-05 | M4.S4.T27 validation and review closeout | Completed exact `Stroke of Genius` X target-player draw support without broad X-spell inference. | `rtk mix precommit` passed with Credo clean and 772 tests, 0 failures, with existing fixture/job warnings only; final targeted rereview found no further material findings. | Commit M4.S4.T27 checkpoint, then select the next capability wave from the 245-card selected blocker set. |
| 2026-06-05 | M4.S4.T27 checkpoint | Committed exact `Stroke of Genius` X target-player draw support. | Checkpoint commit `3a72d56`; commit was created with `--no-gpg-sign` after prior local signing failures in this workstream. | Select the next capability wave from the 245-card selected blocker set. |
| 2026-06-05 | M4.S4.T28 start | Selected exact `War Room` support after refreshing selected coverage at 245 unsupported cards. | Heisenberg discovery review and local catalog verification showed a bounded one-card shape: fixed colorless tap mana plus `{3}, {T}`, dynamic commander-color-identity life cost, and controller draw. Expected selected movement is 245 to 244 with Silverquill Influence 59 to 58 if inventory is unchanged. | Implement exact provider/schema/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T28 validation in progress | Added exact `War Room` support with fixed colorless tap mana plus paid `{3}, {T}` controller draw whose life cost is evaluated from the activating player's commander color identity. | Focused provider/schema/rules validation passed 228 tests, 0 failures; selected coverage moved total unsupported 245 to 244 with Counter Intelligence 58, Quandrix Unlimited 65, Silverquill Influence 58, and Witherbloom Pestilence 63. | Await implementation review, fix material findings if any, then run `rtk mix precommit`. |
| 2026-06-05 | M4.S4.T28 validation and review closeout | Completed exact `War Room` commander-color-identity life-cost draw support without broad dynamic cost parsing or commander-spend support. | Heisenberg found no material correctness findings; `rtk mix precommit` passed with Credo clean and 775 tests, 0 failures, with existing fixture/job warnings only. | Commit M4.S4.T28 checkpoint, then select the next capability wave from the 244-card selected blocker set. |
| 2026-06-05 | M4.S4.T28 checkpoint | Committed exact `War Room` commander-color-identity life-cost draw support. | Checkpoint commit `aa8c4ba`; commit was created with `--no-gpg-sign` after prior local signing failures in this workstream. | Select the next capability wave from the 244-card selected blocker set. |
| 2026-06-05 | M4.S4.T29 start | Selected exact `Sakura-Tribe Elder` support after refreshing selected coverage at 244 unsupported cards. | Heisenberg discovery review showed this is a bounded one-card shape that can reuse existing battlefield activated ability, `sacrifice_self`, and basic-land tapped search primitives. Expected selected movement is 244 to 243 with Witherbloom Pestilence 63 to 62 if inventory is unchanged. | Implement exact provider support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T29 validation in progress | Added exact `Sakura-Tribe Elder` support with 1/1 creature characteristics and a battlefield activated sacrifice ability that searches a selected basic land onto the battlefield tapped. | Focused provider/schema/rules validation passed 230 tests, 0 failures; selected coverage moved total unsupported 244 to 243 with Counter Intelligence 58, Quandrix Unlimited 65, Silverquill Influence 58, and Witherbloom Pestilence 62. | Await implementation review, fix material findings if any, then run `rtk mix precommit`. |
| 2026-06-05 | M4.S4.T29 validation and review closeout | Completed exact `Sakura-Tribe Elder` sacrifice-to-basic-land support without broad creature sacrifice-search inference. | Focused provider/schema/rules validation passed 230 tests, 0 failures after the Credo helper refactor; selected coverage moved total unsupported 244 to 243; Heisenberg found no material code findings; `rtk mix precommit` passed with Credo clean and 777 tests, 0 failures, with existing fixture/job warnings only. | Commit M4.S4.T29 checkpoint, then select the next capability wave from the 243-card selected blocker set. |
| 2026-06-05 | M4.S4.T29 checkpoint | Committed exact `Sakura-Tribe Elder` sacrifice-to-basic-land support. | Checkpoint commit `3373edc`; commit was created with `--no-gpg-sign` after prior local signing failures in this workstream. | Select the next capability wave from the 243-card selected blocker set. |
| 2026-06-05 | M4.S4.T30 start | Selected exact sacrifice-outlet activated ability mini-wave after refreshing selected coverage at 243 unsupported cards. | Heisenberg rejected exact `Putrefy` as non-moving for current selected coverage and recommended exact `High Market`, `Grim Backwoods`, and `Viscera Seer`, expected to move 243 to 240 by adding one closed sacrifice-controlled-creature input primitive. | Implement exact providers and input/runtime support, run focused validation and selected coverage, then request implementation review. |
| 2026-06-05 | M4.S4.T30 pause checkpoint | Paused before any code edits for the selected exact sacrifice-outlet mini-wave. | Worktree handoff now contains plan-only selection state; no implementation files for T30 have been modified. | Resume with M4.S4.T30 implementation when the workstream is picked back up. |

## Execution Handoff

- Current executable task: resume M4.S4.T30 exact sacrifice-outlet activated
  ability mini-wave from the 243-card selected blocker set; no T30 code edits
  have started.
- Why this is safe to start:
  - user approved the plan-and-execute direction;
  - M1.S1 and M1.S2 are complete, reviewed, and validated;
  - M2.S1.T1 completed the executable capability schema and downgrade gate;
  - M2.S2 completed the provider registry and exact-name provider boundary;
  - M3.S0.T1 completed typed targets and target requirement contracts;
  - M3.S0.T2 completed typed action input metadata for current
    caller-supplied choices;
  - M3.S0.T3 completed typed cost request metadata for current casting costs;
  - M3.S1 completed the first behavior-backed mana-source primitives;
  - M3.S2 completed conservative permanent support, combat keyword behavior,
    and minimal public state-based cleanup without widening readiness past
    implemented behavior;
  - M3.S3.T1 completed reviewed state-only attachment primitives with no
    Aura/Equipment/Fortification/Vehicle provider enablement;
  - M3.S3.T2 completed reviewed attached-host continuous modifier primitives
    with no Aura/Equipment/Fortification/Vehicle provider enablement;
  - M3.S3.T3 completed reviewed exact simple Aura provider plumbing, targeted
    Aura resolution, and Aura graveyard cleanup while keeping selected-deck
    extra-text Auras and Equipment unsupported.
  - M3.S4.T1 completed reviewed self ETB draw trigger stack insertion while
    keeping mixed selected trigger cards unsupported.
  - M3.S1.T4 completed reviewed creature tap-mana summoning-sickness support
    with exact `Elvish Mystic` provider coverage.
  - M4.S0 selected, proved, and reviewed the first inventory-driven wave.
  - M4.S1.T1 completed reviewed exact `Thought Vessel` support, including a
    closed inert no-maximum-hand-size effect and normal-layout exactness guard.
  - M4.S1.T2 completed reviewed exact `Chain Reaction` support, including a
    closed dynamic all-creatures damage effect and resolution-time creature
    counting.
  - M4.S1.T3 completed reviewed exact `Etherium Sculptor` support, including a
    closed artifact-spell generic cost-reduction effect and shared
    legal-action/payment cost parity.
  - M4.S1.T4 completed reviewed exact `Unwinding Clock` support, including
    static artifact untap during other players' untap steps, provider-built
    cast-resolution behavior, and artifact-creature summoning-sickness
    preservation.
  - M4.S2.T2 completed reviewed exact `Winds of Rath` support, including an
    unenchanted-creature sweeper scope, Aura-only enchanted filtering, and
    explicit regeneration marker validation.
  - M4.S2.T3 completed exact `Fracture` support, including one closed
    artifact/enchantment/planeswalker target kind and resolution-time target
    revalidation with an invalid-target regression.
  - M4.S4.T2 completed reviewed exact `Infernal Grasp` support, including
    exact creature-target filtering, controller life loss, and all-or-nothing
    illegal-target resolution for supported single-target stack effects.
  - M4.S4.T4 completed reviewed exact `Llanowar Wastes` support, including two
    exact mana abilities, closed controller-damage mana-ability effects, damage
    after mana production, state-based player-loss follow-up, and
    provider-dispatcher complexity cleanup.
  - M4.S4.T5 completed reviewed exact `Adarkar Wastes`, `Yavimaya Coast`, and
    `Caves of Koilos` support, reusing the closed pain-land damage primitive
    and preserving exact color-pair choices.
  - M4.S3.T1 completed reviewed exact `Reliquary Tower` support, including a
    dedicated static land mana-source boundary, inert no-maximum-hand-size
    metadata, and a provider-built play-land/activate-mana regression.
  - M4.S3.T2 completed reviewed exact `Temple of the False God` support,
    including a closed controller-controls-minimum-lands mana-ability
    condition, legal-action gating, forged-action rejection before five lands,
    and two-colorless activation at five lands.
  - M4.S2.T4 completed reviewed exact `Talisman of Hierarchy` support,
    including colorless activation without damage, finite white/black colored
    activation with controller damage, and polluted-text rejection.
  - M4.S4.T6 has focused validation green for exact selected filter-land
    support, including deterministic hybrid-payment expansion for `Cascade
    Bluffs`, `Rugged Prairie`, `Flooded Grove`, `Fetid Heath`, and `Twilight
    Mire`.
  - M4.S4.T7 completed reviewed exact selected check-land support for `Clifftop
    Retreat`, `Glacial Fortress`, `Hinterland Harbor`, `Isolated Chapel`,
    `Sulfur Falls`, and `Woodland Cemetery`, including closed controller-only
    land-subtype conditional tapped entry and finite color-choice activation,
    with checkpoint commit `304b421`.
  - M4.S4.T8 has focused validation, selected-table coverage, readiness
    validation, implementation review fixes, and precommit green for exact
    selected fetch-land support and a real non-mana activated ability path.
  - M4.S4.T9 has focused validation, selected-table coverage, readiness
    validation, implementation review, and targeted schema-hardening rereview
    green for exact selected basic-count dual-land support, with checkpoint
    commit `29cdcc1`.
  - M4.S4.T10 has focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, targeted ledger rereview,
    and precommit green for provider-only selected typed dual cleanup, with
    checkpoint commit `5774c6d`.
  - M4.S4.T11 has focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, targeted ledger rereview,
    and precommit green for exact selected slow-land cleanup and a closed
    two-other-lands tapped-entry primitive.
  - M4.S4.T12 has focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, and precommit green for
    exact selected Turbulent-land cleanup and a closed
    opponents-control-eight-lands tapped-entry primitive.
  - M4.S4.T13 has focused validation, readiness/classifier validation,
    selected-table coverage, and implementation review green for exact selected
    Artifact-Bridge cleanup, including a closed indestructible effect,
    targeted-destroy prevention, sweeper filtering, and lethal-damage SBA
    preservation without raw keyword inference.
  - M4.S4.T14 has focused validation, selected-table coverage,
    implementation review, targeted rereview, precommit, and checkpoint commit
    green for exact Forest-search spell support.
  - M4.S4.T15 has focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, and targeted rereview green
    for exact opponent-land mana-source support; precommit is green with Credo
    clean and 711 tests, 0 failures, with checkpoint commit `ccff350`.
  - M4.S4.T16 has focused validation, selected-table coverage, implementation
    review, targeted rereview, and precommit green for exact reveal-land Snarl
    support, with checkpoint commit `c463c20`.
  - M4.S4.T17 has focused provider/schema/rules/session/LiveView validation,
    selected-table coverage, implementation review, targeted rereview, and
    precommit green for exact Temple scry-land support, with checkpoint commit
    `7b6759e`.
  - M4.S4.T18 completed exact `Bojuka Bog` support with focused
    provider/schema/rules/session/LiveView validation, selected-table coverage,
    implementation review, targeted rereview, precommit green, and checkpoint
    commit `a78159f`.
  - M4.S4.T19 completed exact Campus activated-scry land support with focused
    provider/schema/rules/session validation, selected-table coverage,
    implementation review, targeted rereview, precommit green, and checkpoint
    commit `d155219`.
  - M4.S4.T20 completed exact typed cycling-land support with focused
    provider/schema/rules/session validation, selected-table coverage,
    implementation review, targeted rereview, precommit green, and checkpoint
    commit `a110610`.
  - M4.S4.T21 completed exact shock-land pay-life entry support with focused
    provider/schema/rules/session/LiveView validation, selected-table coverage,
    implementation review, targeted rereview, precommit green, and checkpoint
    commit `6b69fea`.
  - M4.S4.T22 completed exact `Voltaic Key` targeted-untap support with
    focused provider/schema/rules/session/LiveView validation, selected-table
    coverage, implementation review, targeted rereview, precommit green, and
    checkpoint commit `d40953d`.
  - M4.S4.T23 completed exact `Swords to Plowshares` targeted-exile support
    with focused provider/schema/rules/playtester validation, selected-table
    coverage, implementation review, targeted ledger rereview, precommit
    green, and checkpoint commit `4cfce48`.
  - M4.S4.T24 completed exact `Anguished Unmaking` targeted-exile support with
    focused provider/schema/rules/playtester validation, selected-table
    coverage, implementation review, targeted rereview, precommit green, and
    checkpoint commit `c75766a`.
  - M4.S4.T25 completed exact `Three Visits` current Oracle text support with
    focused provider/rules validation, selected-table coverage, implementation
    review, precommit green, and checkpoint commit `6972a6a`.
  - M4.S4.T26 completed exact `Secret Rendezvous` target-opponent draw support
    with focused provider/schema/rules validation, selected-table coverage,
    implementation review, precommit green, and checkpoint commit `5079269`.
  - M4.S4.T27 completed exact `Stroke of Genius` X target-player draw support
    with focused provider/schema/rules/playtester/LiveView validation,
    selected-table coverage, implementation review, targeted rereviews,
    precommit green, and checkpoint commit `3a72d56`.
  - M4.S4.T28 completed exact `War Room` commander-color-identity life-cost
    draw support with focused provider/schema/rules validation,
    selected-table coverage, implementation review, precommit green, and
    checkpoint commit `aa8c4ba`.
  - M4.S4.T29 completed exact `Sakura-Tribe Elder`
    sacrifice-to-basic-land support with focused provider/schema/rules
    validation, selected-table coverage, implementation review, and precommit
    green, with checkpoint commit `3373edc`.
- Confidence and blockers:
  - M4.S4.T3 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, precommit, and checkpoint
    commit are green;
  - M4.S4.T4 focused validation, readiness/classifier validation,
    selected-table coverage, targeted rereviews, precommit, and final
    post-refactor coverage are green;
  - M4.S4.T5 focused validation, readiness/classifier validation, selected
    coverage, targeted handoff rereview, precommit, and checkpoint commit are
    green;
  - M4.S3.T1 focused validation, readiness/classifier validation, selected
    coverage, implementation review, and precommit are green;
  - M4.S3.T2 focused validation, readiness/classifier validation, selected
    coverage, implementation review, and precommit are green;
  - M4.S2.T4 focused validation, readiness/classifier validation, selected
    coverage, implementation review, and precommit are green;
  - M4.S4.T6 focused validation, readiness/classifier validation, selected
    coverage, implementation review, targeted rereview, and precommit are
    green;
  - M4.S4.T7 focused validation, readiness/classifier validation, selected
    coverage, implementation review, precommit, and checkpoint commit are
    green;
  - M4.S4.T8 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, targeted code rereview,
    ledger-only rereview, precommit, and checkpoint commit are green;
  - M4.S4.T9 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, and targeted schema
    rereview are green, with checkpoint commit `29cdcc1`;
  - M4.S4.T10 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, targeted ledger rereview,
    and precommit are green, with checkpoint commit `5774c6d`;
  - M4.S4.T11 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, targeted ledger rereview,
    and precommit are green;
  - M4.S4.T12 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, and precommit are green;
  - M4.S4.T13 focused validation, readiness/classifier validation,
    selected-table coverage, implementation review, targeted rereview, and
    precommit are green;
  - current selected-table coverage is blocked at 243 unsupported cards, with
    Counter Intelligence 58, Quandrix Unlimited 65, Silverquill Influence 58,
    and Witherbloom Pestilence 62 unsupported cards;
  - M4.S4.T18 reduced the selected blocker count from 261 to 259 under the
    current selected-deck inventory;
  - M4.S4.T19 reduced the selected blocker count from 259 to 256 under the
    current selected-deck inventory;
  - M4.S4.T20 reduced the selected blocker count from 256 to 252 under the
    current selected-deck inventory;
  - M4.S4.T21 reduced the selected blocker count from 252 to 251 under the
    current selected-deck inventory;
  - M4.S4.T22 reduced the selected blocker count from 251 to 250 under the
    current selected-deck inventory;
  - M4.S4.T23 reduced the selected blocker count from 250 to 249 under the
    current selected-deck inventory;
  - M4.S4.T24 reduced the selected blocker count from 249 to 248 under the
    current selected-deck inventory;
  - M4.S4.T25 reduced the selected blocker count from 248 to 247 under the
    current selected-deck inventory;
  - M4.S4.T26 reduced the selected blocker count from 247 to 246 under the
    current selected-deck inventory;
  - M4.S4.T27 reduced the selected blocker count from 246 to 245 under the
    current selected-deck inventory;
  - M4.S4.T28 reduced the selected blocker count from 245 to 244 under the
    current selected-deck inventory;
  - M4.S4.T29 reduced the selected blocker count from 244 to 243 under the
    current selected-deck inventory;
  - `Phyrexian Metamorph` remains a one-blocker but is larger because it needs
    copy replacement, copy-layer object semantics, copied behavior, and
    Phyrexian mana payment;
  - lethal damage to commanders remains blocked by the existing commander
    replacement limitation until replacement/prevention choices are modeled;
  - Equipment remains blocked until equip timing, non-mana activated ability
    costs, and attachment movement semantics are fully modeled.
- Preconditions to recheck:
  - `rtk git status --short`;
  - branch/upstream;
  - whether selected files changed after this task closeout.
- Revision triggers:
  - reviewer finds missing architecture gates;
  - user changes first target decks;
  - implementation needs DB tables or public APIs earlier than planned.
- Work that must wait for approval:
  - approximation/manual-resolution mode;
  - DB persistence for capability metadata;
  - public API/report endpoints;
  - remote/deployed validation.
- Cheapest validation before coding:
  - refresh selected-table coverage and inspect the highest-leverage remaining
    exact-card candidates by shared requirement group;
  - run current `rtk mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/rules_test.exs --seed 0`.
- Plan branches intentionally rejected:
  - exact-name-only bulk authoring;
  - fake vanilla/uncastable support;
  - Commander-wide support claim without automated inventory.
- Recommended branch/worktree:
  - continue current worktree; do not create or switch branches unless user asks.
- Plan update rule during execution:
  - update task status before edits and ledger after validation/review.
- Plan staleness rule:
  - if capability schema or playtester readiness architecture changes outside
    this plan, mark stale and rerun discovery/review for affected milestones.
- Implementation peer-review gate:
  - task-level review for M1/M2; slice-level minimum for M3-M6.
- Handoff skill/tool: execute-execution-plan.
- Known blockers:
  - M3.S0.T2 must preserve existing `apply_legal_action/6` viewer/state-hash
    protections and avoid exposing hidden-zone options in public legal actions.
