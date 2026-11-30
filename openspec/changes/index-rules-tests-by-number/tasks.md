**Status 2026-11-30 (resumed after the 2026-11-27 pause).** The plan is complete: plan review ran two rounds, round 2 found no material findings, and its minor findings are fixed (design Plan Review Evidence). Tasks 1.1 to 1.3 are done. Next step: the owner's approval at task 1.4, including design Decision 5's permission to read lines of the local rules file. Apply then waits on entry 1 being archived. The branch sits on `e39c6135` because `main` lacked the archived analysis.

Status: planned 2026-11-27 on branch `claude/nifty-easley-6eb741`; plan review rounds are recorded in design Plan Review Evidence. Apply waits on task 1.4 and on entry 1, `promote-rules-coverage-tracking`, being archived. One contributor works at a time and the orchestrator commits (design Decision 11). The write set is `tests/Grimoire.GameRules.Tests/RuleIndex/**`, `tests/Grimoire.GameRules.Tests/Engine/**`, `tests/Grimoire.GameRules.Tests/Grimoire.GameRules.Tests.csproj`, `docs/development/development.md`, `scripts/rules-coverage/README.md`, and this change's directory; `scripts/rules-coverage/data/**` only under design Decision 5's owner-approved correction; the archive also writes `openspec/specs/mtg-rules-capabilities/spec.md`. Nothing else is edited.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate index-rules-tests-by-number --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`
- [x] 1.2 Run independent plan review of the proposal, the delta, the design, and this ledger against the archived roadmap, the rules library's tests, decision records 0002 and 0005, and the `mtg-rules-capabilities` main spec; fix and rereview material findings until none remain; record each round, including the no-further-material-feedback closeout, in design Plan Review Evidence
- [x] 1.3 Commit the plan, signed, on the planning branch
- [ ] 1.4 Get the owner's approval of the plan, including design Decision 5's permission for the implementer and the tagging reviewer to read lines of the owner's local rules file: that text goes to the model provider and stays in local session transcripts, and only rule numbers reach the repository, evidence, or messages; decision record 0005's rule that rule text or its derivatives need a new decision is not triggered, because nothing is kept (design Decision 5); record the answer in design Plan Review Evidence

## 2. Preconditions

- [ ] 2.1 Confirm entry 1 is archived and merged; read its synced "Maintained Staple And Milestone Deck Coverage Tracking" requirement and confirm the taxonomy's committed path (from entry 1's design layout) and its `capabilities[].id`, `rules`, and `present` fields, and the tool's `pin`, `rank`, and `deck` modes and `pnpm check:rules-coverage` script that design Decision 5's anchor route uses. If any differs from design Decision 5, update the design and the delta to match, run one independent plan review round of that edit recorded in design Plan Review Evidence, and tell the owner, before writing code
- [ ] 2.2 Add `RuleIndex/RuleNumbers.cs`, `RuleIndex/RuleAttribute.cs`, and `RuleIndex/LibraryContractAttribute.cs` (design Decisions 2 and 3), the project's global `using`, and `RuleIndex/RuleNumbersTests.cs`. Tag one engine test as a trial and confirm with `--list-tests` (or the runner's equivalent) that its `Rule` traits show the number and each ancestor; record the command and output in design Implementation Evidence. Also trial one malformed number and confirm discovery still succeeds and the raw value appears as a trait (design Decision 2)
- [ ] 2.3 Owner: download the current Comprehensive Rules text by hand in a browser, save or copy it (never link it) into `.tmp/catalog-imports/` of the checkout that runs the check, and give its edition date; optionally also save an older edition and give its date. If the owner declined reading at task 1.4, the file is still needed for task 4.5, and tagging does not wait on it

## 3. Index, Anchor Coverage, And Tagging

- [ ] 3.1 Add `RuleIndex/RuleIndexTests.cs` with the checks of design Decision 4 as functions over methods and a scope namespace, and a probe test per check that proves it fires
- [ ] 3.2 Add `RuleIndex/AnchorCoverageTests.cs` (design Decision 5) with a probe that a present anchor with no covering number fails and an absent one is reported
- [ ] 3.3 Tag every test method under `Engine/Foundation` (42 at `e39c6135`) with `[Rule]` or `[LibraryContract]` per design Decision 5's tagging method; keep existing comment citations
- [ ] 3.4 Tag every test method under `Engine/Mana` (85)
- [ ] 3.5 Tag every test method under `Engine/Resolution` (90)
- [ ] 3.6 Tag every test method under `Engine/Turn` (58)
- [ ] 3.7 Run the library test project. For any present anchor the anchor coverage test reports uncovered, add the behavior test design Decision 5 calls for, or stop and ask the owner about a wrong anchor; record the counts, the uncovered absent anchor list (from the `--filter-namespace '*RuleIndex*' --show-live-output on --output detailed` run of design Decision 13), and any anchor finding in design Implementation Evidence

## 4. Local Anchor Check

- [ ] 4.1 Add `RuleIndex/LocalRulesAnchorCheck.cs` with the path rule, the existence check, and the diff of design Decisions 6 and 7
- [ ] 4.2 Add `RuleIndex/LocalRulesAnchorCheckLogicTests.cs` with the synthetic-text cases of design Decision 8
- [ ] 4.3 Add `RuleIndex/LocalRulesAnchorCheckTests.cs` with the two explicit facts; confirm both report skipped with no environment variables, and that the default run does not run them
- 4.4 **Retired (plan review round 1):** the owner's download moved to task 2.3
- [ ] 4.5 Run the explicit check on the owner's edition from task 2.3 (and the diff, if an older edition was given); fix any missing number by correcting the test tag, or by design Decision 5's anchor route; record the file's SHA-256, the edition date, the parser version, the counts, and the result in design Implementation Evidence, numbers and digests only

## 5. Documentation

- [ ] 5.1 Add the rule-index paragraph and the two commands to "Rules Library Tests" in `docs/development/development.md` (design Decision 12)
- [ ] 5.2 Add the "Local Rules Reference" section to `scripts/rules-coverage/README.md` (design Decision 12)
- [ ] 5.3 Confirm on the pinned runner that `--filter-trait "Rule=704"` selects exactly the tests that declare 704 or a rule beneath it, and that the documented explicit command runs only the two explicit facts; correct the documents if a flag differs

## 6. Validation, Review, And Archive

- [ ] 6.1 Run `pnpm validate`, `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm exec openspec validate index-rules-tests-by-number --strict`; fix failures. Run the explicit performance command from `docs/development/development.md` once and keep its p95 values and machine load for evidence item 6
- [ ] 6.2 Lane R1, code and tests (design Decision 14); fix and rereview until no material findings remain
- [ ] 6.3 Lane R2, tagging accuracy: every `[LibraryContract]` test, and the 30-test sample (design Decision 14); retag and resample if more than 3 disagree; fix and rereview until no material findings remain
- [ ] 6.4 Lane R3, rules text and terms, on the whole diff (design Decision 14); fix and rereview until no material findings remain
- [ ] 6.5 Fill the eight Implementation Evidence items and this entry's own evidence (design Decision 15), with each review round. Record in Implementation Evidence, and in the handoff message to the orchestrator, that new engine tests in `surface-card-interactions` must be tagged (design Decision 11); no file outside the write set is edited
- [ ] 6.6 Commit each slice when its section completes, with its evidence and checkbox state, each passing the library test project: A, task 2.2 (helpers, attributes, and their tests); B, section 3 (the index test, the anchor coverage test, and all tagging together, because the index test fails until every engine test is tagged); C, section 4; D, section 5. Review fixes land as further commits, and the last commit holds section 6's evidence; archive with normal spec sync after validation and review, committing the archive move and the main-spec change together
