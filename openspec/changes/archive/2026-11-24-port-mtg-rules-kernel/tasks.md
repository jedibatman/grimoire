Tasks 1.1 to 1.3 are the completed history of the plan approved on 2026-11-20. The Repository Owner redirected the design on 2026-11-23; items marked **Superseded** below describe what no longer applies, and task 1.4 onward is the current plan.

## 1. Plan Approval And Program Alignment

- [x] 1.1 Strictly validate the proposal, design, two capability deltas, and task graph. Confirm:
  - the `mtg-rules-capabilities` delta matches the umbrella handoff for this child, and the baseline routing in design Decision 1 leaves no requirement unowned;
  - the `modern-dotnet-platform` delta adds only the pure library requirement;
  - archive mode is normal sync;
  - no Phoenix file, no `Grimoire.Server/**` source file, no Dockerfile, no Compose file, and no CI workflow file changes, and no step reads or writes the preserved database.

  Inspect the parsed deltas with `--deltas-only`.

  **Superseded (2026-11-23):** this validation covered the golden-parity design, including its MODIFIED baseline requirement, which the redirect drops. Task 1.4 revalidates.
- [x] 1.2 Complete independent plan review in three lanes:
  - **Determinism and encoding:** the ETF table, the canonicalizers, term order, map order, the shuffle, stored-hash semantics, the OTP cross-check, the load-order rerun, and `TermJson`.
  - **Rules semantics and slicing:** golden coverage of the Phoenix tests, the trace model, the walk drivers, redaction, the unsupported catalog, file ownership, and lane independence.
  - **Platform and downstream contracts:** the library placement against decision record 0004, the purity and surface tests, the reference-boundary test, the public surface that 5.5 and 5.7 need, the handoffs, and the performance budget.

  Incorporate material findings, rereview to no material feedback, and record each lane in the design's Plan Review Evidence. Lanes run: Round 1 and Round 2, one combined lane covering all three (closed with no material findings in Round 2); Round 4, the determinism and encoding lane and the rules semantics and slicing lane; Round 5, those two lanes rereviewing Round 4 and the platform and downstream-contracts lane's first pass. Round 6, all three lanes rereviewing Round 5, where the determinism and encoding lane closed with no material findings; and the Round 6 Closeout, where the rules semantics and slicing lane and the platform and downstream-contracts lane rereviewed the Round 6 changes and closed with no material findings. All three lanes closed with no material feedback.

  **Superseded (2026-11-23):** the lanes reviewed the golden-parity design. Their encoding, map-order, export, and stored-hash findings no longer apply (design Plan Review Evidence). Task 1.4 runs one combined review of the redirect.

- [x] 1.3 The design records the Repository Owner's ruleset and banlist ownership decision with its 5.5 reconciliation (Decision 1, formerly OD-1) and the orchestrator's permanent-contract decision (Decision 3, formerly OD-2); Open Decisions is empty. Apply these umbrella edits to `openspec/changes/modernize-grimoire-platform/`:
  - **Decision 2 child row** for `port-mtg-rules-kernel`: add **MODIFY** `modern-dotnet-platform` (pure library requirement), and name the pure C# library `Grimoire.GameRules`.
  - **Handoff table:** add `port-mtg-rules-kernel` to the `modern-dotnet-platform` row's owning children.
  - **Decision 3:** `Decks` may also depend on the pure `Grimoire.GameRules` library (Commander construction warnings use the capability layer), beside `Playtesting`.
  - **Dependency graph:** add an edge from the rules kernel to decks/import for the capability layer, alongside the existing edge to playtesting.
  - **Legacy traceability rows:**
    - "MTG rules `Source Policy`": the banlist read side (shape, `SELECT`-only grant, and reader) goes to `migrate-decks-and-import`; the banlist writers, ingestion, and operator commands and the whole ruleset persistence half go to `migrate-commander-playtesting`. This child keeps the pure structure parser.
    - "Commander coverage M1": the classifier, requirement records, and grouping stay with the rules child; both coverage command modes go to `migrate-commander-playtesting`.
  - **Compatibility row** "`Action.input_keys` atom/string behavior": record the disposition from design Decision 4 (string keys at the untrusted boundary; atom keys only inside hashed terms).
  - **Task 5.6:** append the capability list and the dated decisions: the permanent `etf-sha256-v1` contract with its raw-map rule, the golden export with its raw-map check and load-order rerun, the handoffs, and the owner's ruleset and banlist ownership decision.
  - **Task 5.5:** append the handoff from design Decision 1. Consume `Grimoire.GameRules` for snapshot normalization and capability warnings, and do not reimplement them. Decks maps catalog rows onto the library's `CatalogCardFacts`; Catalog does not reference the library. `ICatalogDeckCards` is derived from the record frozen in this child's task 2.6 commit and waits for it. Capability-warning tasks wait for this child's task 3.6 commit, the Slice 3 integration commit that lands lane C's `CardSnapshotNormalizer` and `CapabilityBundle.Build`. Pass `builtAt` as `ElixirDateTime.FromDateTimeOffset(TimeProvider.GetUtcNow(), 6)`. Keep the banlist read side with `SELECT` only. Add the first server reference and the `Dockerfile.target` lines.
  - **Task 5.7:** append the handoff from design Decision 1: the public surface, the adapter canonicalizer and AI hash on the library encoder under the raw-map rule, no omniscient projection in the browser, the golden export extension, the catalog coverage projection, both coverage command modes, and the owner decision (the ruleset tables, the banlist writers and grant extension, ingestion, every rules and banlist operator command including rules-ingest on `RulesetStructureParser`, and latest-completed ruleset selection).
  - **Shared generated files:** confirm the umbrella rule from the `migrate-collection` planning commit is present (umbrella design Decision 1), and reference it from task 5.6; among shared files this child edits only `Grimoire.slnx` and `tests/Grimoire.Server.Tests/Grimoire.Server.Tests.csproj` (design Decision 16).

  Commit the approved plan with the umbrella edits.

  **Superseded in part (2026-11-23):** the umbrella text recording `etf-sha256-v1`, the raw-map rule, the golden export, `ElixirDateTime`, the atom-key disposition, and the old commit points (tasks 2.6, 3.6, and 4.5) is realigned by task 1.4. The ownership decision, the routing, and the reference rule stand.

- [x] 1.4 Apply the owner redirect of 2026-11-23:
  - **Rewrite the change documents:** the proposal, design, and both deltas. The `mtg-rules-capabilities` delta drops the MODIFIED baseline requirement and replaces "Canonical Term Hash Contract" and "Golden Parity" with "Canonical State Hash And Seeded Shuffle" and "Behavioral Test Specification". Its redaction, unsupported-outcome, capability, and performance requirements no longer compare against another implementation. The `modern-dotnet-platform` delta uses ordinal string ordering.
  - **Validate:** run strict validation, and inspect the parsed deltas with `--deltas-only`.
  - **Align the umbrella** (`openspec/changes/modernize-grimoire-platform/`). Done in Round 7 (2026-11-23):
    - **Task 5.6:** names ported behavior tests, seeded properties, and pinned vectors as the proof, and records the redirect (`canonical-json-sha256-v1`, `sha256-rank-v1`, no golden export).
    - **Task 5.5:** the frozen `CatalogCardFacts` lands in the task 2.3 commit and the capability layer in the task 3.4 commit; `builtAt` is a `DateTimeOffset` (`TimeProvider.GetUtcNow()`).
    - **Task 5.7:** `CanonicalHash` over `RulesValue` and `SeededRank` replace the term encoder; there is no golden export to extend; the surface freezes in the task 2.5 commit and every legal-action family lands in the task 4.3 commit.
    - **Design:** the child row, the Decision 7 "Pure rules kernel" row, the "Rules compile but differ" risk, and the `Action.input_keys` compatibility row (string keys only, in an ordered pair list).
    - The enduring-handoff row for `mtg-rules-capabilities` in umbrella design Decision 2 now names ported behavior tests, determinism properties, and pinned format vectors instead of golden parity.
  - **Review and commit:** run one combined independent plan review (design Decision 16), fix and rereview to no material feedback, and record it as Round 7 in the design's Plan Review Evidence. Commit the redirect with the umbrella edits, then notify the 5.5 and 5.7 orchestrators that their re-plans can start from design Decision 1.

  Done 2026-11-23: the proposal, design, and both deltas are rewritten; Round 7's independent plan review found 3 material and 12 minor items, all fixed, and its rereview found no material findings (its four minor notes are fixed too). Strict validation passes for this change and the umbrella, and the OpenSpec and documentation checks pass. Committed with the umbrella edits.

## 2. Foundation (Orchestrator, Serial)

- [x] 2.1 Salvage the skeleton and guards from `.claude/worktrees/agent-abc90deee22c25dec` (design Decision 11), rebasing the shared files first:
  - **Copy unchanged:** both project files, `CultureRules.globalconfig`, the test `Directory.Packages.props`, the `Grimoire.slnx` and `Grimoire.Server.Tests.csproj` edits, `MetadataScanner.cs`, `PurityProbes.cs`, and `RepositoryPaths.cs`.
  - **Rework (these depend on the term model):**
    - retarget `PurityRules.cs` to this design;
    - re-anchor `PurityRuleTests.cs`, `LibraryProjectTests.cs`, `PublicSurfaceTests.cs`, `GameRulesReferenceBoundaryTests.cs`, and `GameRulesReferenceProbes.cs` on a surviving type such as `RulesContract`;
    - rewrite `StableSort` into `Canonical/` with only a stable `By(source, keySelector, comparer)` and an ordinal string helper;
    - rework `SortedKeyed` into `Canonical/` with `StringComparer.Ordinal` only;
    - remove "design Decision N" comments and banned vocabulary.
  - **Discard:** the rest of `Terms/**`, its tests, and the old `PublicSurface.txt` contents.
  - **Add the guard fixes, each with a probe:**
    - dates through an explicit member list, with local-time members banned;
    - the case-insensitive regex source scan;
    - the ordinal-only string comparison rule;
    - the `Enumerable.Shuffle`, `CountBy`, and `AggregateBy` ban;
    - the no-provider formatting ban, including the provider-less interpolation handler;
    - comparer-less sorts, minimums, maximums, and binary searches keyed by strings or generic parameters;
    - `dotnet_code_quality.*` options in the analyzer-weakening scan;
    - the reference-boundary method-body rule, with an async probe;
    - the vocabulary scan over identifiers and comments only (a small lexer drops string and character literals), with a probe that has a banned identifier, a banned comment, and an allowed string literal.
  - **Reconcile and verify:** reconcile the allowlist against a skeleton library's emitted references, and record the result in Implementation Evidence. Keep the `NotImplementedException` probe checked and its library scan off. Pass every architecture test.
  - **Evidence (2026-11-23):** salvage, allowlist reconciliation, and guard fixes recorded in design Implementation Evidence; every architecture test passes, including 4 of 4 reference-boundary tests in `Grimoire.Server.Tests`.
- [x] 2.2 Implement `Canonical/**` (design Decisions 4 and 5):
  - `RulesValue` with its map case (ordinal keys, duplicate keys refused at any depth);
  - `CanonicalWriter`, with the public `Write(RulesValue)`;
  - `CanonicalHash`, with the public `Compute(string tag, params RulesValue[] parts)` and the reserved domain tags;
  - the event chain helper over raw digests;
  - `SeededRank` and the shuffle ranking.

  Add the pinned format vectors (design Decision 12), including the nested-map vector and its duplicate-key refusal.
  - **Evidence (2026-11-23):** `Canonical/**` with pinned vectors, including the nested-map vector and its duplicate-key refusal; covered by the 52 passing `Grimoire.GameRules.Tests`.
- [x] 2.3 Implement the typed records (design Decision 3): every state record, including `SetupState`, `CombatState`, and `CommanderState`, with each record's canonical write; the closed ability and effect hierarchy and `CardCapability`; `CatalogCardFacts` and `CatalogCardFace` with the member-list test (design Decision 9); `CatalogCardSnapshot`; `SnapshotBundle` and its digest; `RulesetManifest`, `BanlistManifest`, and `DeckCommander`; `Format`; and `RulesContract`.
  - Create lane C's public entry-point stubs and the three code-set files (`RulesErrorCodes`, `CapabilitySchemaErrorCodes`, and `DeferredEffectReasons`), empty.
  - Port the `contracts_test.exs` tests.
  - Record each record's source in the Source Map and the first Test Mapping rows.
  - Commit, and notify the 5.5 orchestrator that `CatalogCardFacts` is frozen.
  - **Evidence (2026-11-23):** records, stubs, and code-set files landed; `contracts_test.exs` tests ported (Test Mapping); `CatalogCardFacts` frozen with 17 members and noted for 5.5. Release build 0 warnings, format clean, `Grimoire.GameRules.Tests` 52 of 52, `Grimoire.Server.Tests` 383 of 383; implementation review 1 material and 8 minor, all fixed; rereview no material findings.
- [x] 2.4 Implement the engine foundation (design Decisions 6 to 8 and 10):
  - **Engine:** the `RulesEngine` facade and dispatcher, `NewGame` (seat validation, zone building, the shuffle, and opening hands), `Replay` and `ReplayFromGame`, `AdvanceUntilChoice`, the views, modifier derivation, and the legal-action composition;
  - **Failures:** `RulesResult` and `RulesError`, and `RulesErrorCodes` and `DeferredEffectReasons` filled from the ported source (`CapabilitySchemaErrorCodes` is lane C's to fill);
  - **Lanes:** every lane file as a stub from the cross-lane call map, recorded in Implementation Evidence;
  - **Test support:** `TestGames`, `TestCards`, and the `SeededWalker` skeleton with its seeded-rank choice (`["walk", step, actionId]`, and `["walk", step, actionId, inputKey, optionId]` for inputs) and its log of action identifiers, arguments, and expected hashes.

  Port the four game-creation and view tests, and add the hash-memo copy test.
  - **Evidence (2026-11-23):** landed as recorded in design Implementation Evidence (Task 2.4): the facade, game creation, views, replay, the two filled code sets, 17 lane stub files, and test support; `Grimoire.GameRules.Tests` 81 of 81, `Grimoire.Server.Tests` 383 of 383, Release build 0 warnings, format clean.
- [x] 2.5 Obtain an independent implementation review of Slice 2; fix and rereview material findings. Settle public names against CA1000, CA1710, CA1716, and CA1720, and freeze `PublicSurface.txt`, the stub signatures, and the call map. Commit the slice, and notify the 5.7 orchestrator that the surface is frozen.
  - **Evidence (2026-11-23):** Slice 2 reviews: tasks 2.1–2.3 (1 material, 8 minor; rereview clean) and task 2.4 (4 material, 9 minor; rereview clean, 3 minor fixed or recorded). Every analyzer at `latest-all` reports no CA1000, CA1710, CA1716, or CA1720 warning. `PublicSurface.txt`, the stub signatures, and the cross-lane call map are frozen at this commit; 5.7 is notified through this ledger.

## 3. Capability Layer And Turn Structure

- [x] 3.1 Lane C (write scope `Snapshots/**`, `Capabilities/**`, and `Provenance/**` in the library and the matching test directories, excluding the task 2.3 record files), starting at the task 2.3 commit:
  - **Capabilities:** port `CardSnapshotNormalizer`, the semantic `CapabilitySchema` with `CapabilitySchemaError`, the provider contract and registry, the 14 providers in their declared order, `InitialCapabilities`, `CapabilityBundle.Build`, `CapabilityClassifier`, `CapabilityRequirement`, and `CoverageGrouping`.
  - **Ported tests:** `capability_bundle_test.exs` (64), `capability_coverage_test.exs` (6), `card_snapshot_adapter_test.exs` (5), and the `decks_playtest_test.exs` 242 grouping assertion.
  - **Parser:** port `RulesetStructureParser` and the parser assertions of `rulesets_test.exs` (4) over synthetic rules text; the persistence assertions go to 5.7.

  Report Test Mapping and Behavior Changes rows. Rebase onto the task 2.5 commit before integration.
  - **Evidence (2026-11-23):** lane C landed: the normalizer, the public `CapabilitySchema` with `CapabilitySchemaError`, 45 schema codes, `CapabilityUnsupportedReasons`, the registry with `InitialCapabilities` and 14 providers in order, 85 selected mana sources, `CapabilityBundle.Build`, the classifier, coverage grouping, and `RulesetStructureParser`; 64 bundle, 6 coverage, 1 grouping, 5 normalizer, and 4 parser tests ported, plus the every-basic-land, code, and mana-value tests. Behavior Changes 29–38; Test Mapping rows recorded.
- [x] 3.2 Lane T, starting at the task 2.5 commit: port setup and mulligans, the draw step, turns and step advancement, priority in APNAP order, the stack skeleton, the state-based-action framework, the untrusted boundary with its four checks, and the turn legal actions. Port the lane's `rules_test.exs` tests (about 15) and report Test Mapping and Behavior Changes rows.
  - **Evidence (2026-11-23):** lane T landed: setup and mulligans, the draw step, step and turn advancement, APNAP priority, the stack skeleton, the state-based-action framework, the untrusted boundary, and the turn legal actions; 21 source tests ported, 13 tests (including one new) skipped only on lane M or R stubs and listed in the Test Mapping. Behavior Changes 21–28. Shared-file edits adopted by the orchestrator: `TurnState.DrawStepDrawn` and `TurnState.EmptyLibraryDrawPlayerIds` in `Bookkeeping.cs`, `NextLivingPlayerAfter` in `GameState.Objects.cs`, `PublicSurface.txt`, and the code-set test.
- [x] 3.3 Implementation review of lanes C and T; fix and rereview material findings.
  - **Evidence (2026-11-23):** lane T review: 2 material (a lost active player skipped the next seat; an empty-library draw froze the game) and minors, fixed; rereview found the empty-library loss waits for a state-based check, which task 4.3 now owns, and two minors, fixed. Lane C review: 2 material (Wastes had no mana; schema errors had no public producer) and minors, fixed; rereview clean, its Snow-Covered Wastes minor fixed by the orchestrator with the snow basics added to the basic-land names. Integrated: `Grimoire.GameRules.Tests` 212 passed, 13 skipped, 0 failed; reference-boundary tests 4 of 4; Release build 0 warnings; format clean.
- [x] 3.4 Orchestrator: integrate both lanes, port `Scenario` with `ScenarioError` and the three `scenario_test.exs` tests, update `PublicSurface.txt` and the tables, and run every test. Tests blocked only by lane M or R stubs are listed. Commit the slice, and notify the 5.5 and 5.7 orchestrators that the capability layer has landed.
  - **Evidence (2026-11-23):** lanes C and T integrated in 7b33ef2. `Scenario`, `ScenarioError` with `ScenarioErrorCodes` (`game_not_created`, `action_failed`, `replay_failed`), `ScenarioResult`, and the typed summary records landed with the three `scenario_test.exs` tests and four new ones (creation failure, empty slot, replay failure through an internal seam, summary contents); Behavior Changes 39–40; Decision 2 lists the new public types. Review: 1 material (a failed replay lost its reason) and minors, fixed and checked by the orchestrator. `Grimoire.GameRules.Tests` 220 passed, 13 skipped (the lane T tests listed in the Test Mapping, blocked only on lane M or R stubs), 0 failed; reference-boundary 4 of 4. 5.5 and 5.7 are notified through this ledger that the capability layer has landed.

## 4. Mana, Casting, Resolution, And Combat

- [x] 4.1 Lane M, starting at the task 3.4 commit: port the mana pool and cost operations, costs and cost requests, activation cost requests, land plays and entry conditions, mana abilities and color choices, casting from hand and the command zone, commander tax, cost reducers, activated abilities, and the mana, land, cast, and activation legal actions. Port the lane's `rules_test.exs` tests (about 77) and report rows.
  - **Evidence (2026-11-23):** mana pools and payment (`ManaPayment.cs`), costs and cost requests, land plays and entry conditions, mana abilities and color choices, casting from hand and the command zone with commander tax, cost reducers, activated abilities, and their legal actions; 81 tests under `Engine/Mana/`. Review found 3 material (Fabled Passage counted lands before the fetched land entered, search and other tests stopped at the stack, cast-time X checks untested) and minors, fixed in task 4.3.
- [x] 4.2 Lane R, starting at the task 3.4 commit: port effect resolution, targets and resolution-time revalidation, deferred effects with their reasons, the commander replacement blocker, attachments and invalid-attachment detaching, Auras, triggers, combat with lethal and commander damage, and the combat and resolution-choice legal actions. Port the lane's `rules_test.exs` tests (about 70) and report rows.
  - **Evidence (2026-11-23):** effect resolution (`GameState.ResolutionEffects.cs`), targets and resolution-time rechecks, deferred effects, the commander replacement deferral, attachments and Auras, triggers, and combat with commander damage; 75 tests under `Engine/Resolution/`. Review found 5 material (searched lands skipped their own enters-tapped rules, the Fabled Passage count, no search resolution test, an effect draw from an empty library lost only by accident, dropped cast-time target checks) and minors, fixed in task 4.3.
- [x] 4.3 Orchestrator: integrate both lanes, complete the walker's input filling, and make every ported test pass. Turn on the `NotImplementedException` library scan and pass it. Turn every `[Fact(SkipExceptions = [typeof(NotImplementedException)])]` test from lane T into a plain fact. Run `CheckStateBasedActions` whenever a player would receive priority (rule 704.3), so that a recorded empty-library draw, zero life, and lethal damage take effect without waiting for a resolution, and test it. Update the tables. Obtain implementation review of each lane; fix and rereview material findings. Commit the slice, and notify the 5.7 orchestrator.
  - **Evidence (2026-11-23):** lanes M and R integrated with no file overlap; every `SkipExceptions` test is a plain fact and the `NotImplementedException` scan always runs. State-based actions run before priority after every applied action when one is pending and repeat until none applies; a lethally damaged commander stays with a deferral instead of stopping the game. The walker fills list inputs with distinct options. Both lane reviews' findings fixed, plus the X bound with cost reducers, commander identity from every zone, searches that may find nothing, and four Elixir tests no lane had ported. Behavior Changes 41–68, Test Mapping for lanes M and R, and the Risks updated. Rereview of the integration: nothing material, 5 minors fixed; focused rereview of those fixes: nothing material, and its 2 minors (two error codes nothing returned) fixed by removing them. `Grimoire.GameRules.Tests` 433 passed, 0 skipped; `Grimoire.Server.Tests` 383 passed. 5.7 is notified through this ledger that the rules engine is complete.

## 5. Proof

- [x] 5.1 Determinism lane (`Properties/Determinism/`): the design Decision 12 properties over 32 seeds of 400-step walks. They include replaying each walker log (action identifier, arguments, and expected hash) through `ApplyLegalAction`, and the reviewed exception list for legal actions that cannot apply.
  - **Evidence (2026-11-24):** `Properties/Determinism/` (259 tests) passes over 32 seeds of 400-step walks on the expanded fixtures; the reviewed exception list is empty and guarded; `WalkCoverageTests` requires every listable action type and every input kind. Details in Implementation Evidence.
- [x] 5.2 Redaction lane (`Properties/Redaction/`): the leak check, legal-action secrecy, and hidden-card permutation invariance (design Decision 8) at redaction-scenario and walk checkpoints, with the reviewed reveal allowlist.
  - **Evidence (2026-11-24):** `Properties/Redaction/` (45 tests) passes at scripted-scenario and walk checkpoints; the 2-entry reveal allowlist (own `search_options`, own `scry_card`) is guarded by a walk aggregate, stripped payloads are leak-scanned, and negative tests show each check can fail.
- [x] 5.3 Code-set lane (`CodeSets/`): both directions of the closed-set check for rules errors, capability-schema errors, deferred-effect reasons, and capability unsupported reasons, plus one test per named baseline boundary that lacks one.
  - **Evidence (2026-11-24):** `CodeSets/` passes for five closed sets (rules errors, capability-schema errors, deferred-effect reasons, capability unsupported reasons, scenario errors), both directions; test helpers assert set membership; dead `empty_library` and `target_missing` rules errors removed (Behavior Change 69); missing baseline-boundary tests added.
- [x] 5.4 Performance lane (`Performance/`): the three explicit budgets (design Decision 13) and the documented command, over performance walks with their own 2,500-step cap. Seeds are drawn in a fixed sequence until walks reach both 1,000 actions and 2,000 events, and the run fails after 50 seeds without one. Record the results in Implementation Evidence; fix any miss.
  - **Evidence (2026-11-24):** `Performance/` budgets pass with the documented command: on the expanded fixtures, NewGame p95 2.296 ms (25 ms), decision step p95 2.901 ms (5 ms), replay of 1,000 actions max 12.174 ms (2 s, asserted on every repetition). These are the single rerun after the broad-review fixes, on a machine that was not idle; design Implementation Evidence holds the same table.
- [x] 5.5 Orchestrator: complete the Test Mapping (all 252 source tests) and the Behavior Changes table. Obtain an independent evidence review of Slice 5; fix and rereview material findings. Commit the slice.
  - **Evidence (2026-11-24):** Test Mapping covers all 252 source tests (enumerated from the deleted sources at `f007ac9^`), Behavior Changes runs to row 69. Independent evidence review found 1 material item (thin walk fixtures: 13 casts across 32 walks, 3 of 9 input kinds) and 10 minors; fixtures were expanded (cheap removal, counter, Aura, triggers, search, scry, activated artifacts, X spells, shock lands, four commanders) with coverage guards, and every minor was fixed. Rereview found nothing material. Build 0 warnings; format clean; GameRules 757 passed, 3 explicit performance tests skipped; `check:openspec` and strict validation pass.

## 6. Documentation And Full Gate

- [x] 6.1 Update `docs/architecture.md` (the library, its boundary, and its consumers) and the backend development guide under `docs/development/` (the library's tests and the performance command).
  - **Evidence (2026-11-24):** `docs/architecture.md` describes the rules library, its purity boundary, hashing, redaction, public surface, and its consumers (decks first, then the playtester); `docs/development/development.md` has a Rules Library Tests section with the explicit performance command; `README.md` states the library is built with no consumer yet. Corrected after the broad review; `check:docs` and `check:naming` pass.
- [x] 6.2 Run the full gate:
  - the repository validation gate;
  - strict validation of every change and main spec, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`;
  - the secret and local-path scans.

  Obtain broad implementation and evidence review; fix and rereview material findings. Update Implementation Evidence, and commit the slice.
  - **Evidence (2026-11-24):** broad review found 4 material items (an impossible status scenario, the colon-clause pattern, UTF-16 checked only in the writer, and a commander check that deferred a whole countering item) and a set of minors; all were fixed with tests, Behavior Changes rows 1, 25, 34, 36, and 38 were corrected, 54 and 57 withdrawn, and 70 added, as recorded in Implementation Evidence. Rereview found nothing material; its two optional minors were applied. `pnpm validate` passed in 5m14s: GameRules 771 of 774 (3 explicit performance tests not run by default), 2,565 integration, 383 unit, 547 browser, scripts, image, and the validate stack. Strict validation of all 6 changes and 13 main specs, `check:openspec`, `check:docs`, `check:naming`, and `git diff --check` pass. The local-path scan finds only intentional guard assertions and route vectors, and the secret pattern scan of the change's diff finds nothing.

## 7. Archive

- [x] 7.1 Verify every added requirement and scenario of both capabilities, and every scenario of the baseline requirements this child owns in full (design Decision 1). Record the scenario map in the design, listing as handoffs the coverage command modes (5.7), the banlist reader scenarios (5.5), and the banlist ingestion and ruleset persistence scenarios (5.7).
  - **Evidence (2026-11-24):** the design's Scenario Map maps 56 scenarios to tests read against their THEN clauses (30 added `mtg-rules-capabilities`, 8 added `modern-dotnet-platform`, 18 from the five baseline requirements owned in full) and lists 11 handoffs: the coverage command modes, ruleset persistence, and banlist ingestion to 5.7, and the banlist reader to 5.5. Six scenarios lacked a test asserting their THEN clause and gained one. Build 0 warnings, format clean, GameRules 808 passed with the 3 explicit performance tests not run, the reference-boundary tests pass, and strict validation, `check:openspec`, and `check:naming` pass.
- [x] 7.2 Rehearse `openspec archive` in a throwaway worktree, archive with normal sync, tick umbrella task 5.6, and commit the archive move with the main-spec mutation.
  - **Evidence (2026-11-24):** a rehearsal in a throwaway worktree archived with normal sync (+1 `modern-dotnet-platform`, +7 `mtg-rules-capabilities` requirements; no MODIFIED blocks), and strict validation, `check:openspec`, and `check:docs` passed. Archiving expires this change's naming exemption, which exposed the library's own vocabulary guard (its word list, probe, and expected findings); the same commit removes the exemption, adds a path-scoped allowance for those three files with naming cases on both sides, drops the README link to this change, and ticks umbrella task 5.6. `check:naming` reports no hits and `test:naming` passes 113/113.
