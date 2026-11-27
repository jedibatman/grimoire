**Paused 2026-11-27.**
- **Done.** The branch was fast-forwarded to `e39c6135`, which holds the archived analysis; no further merge is needed. The proposal, design, delta spec, and tasks are drafted. Task 1.1's four checks passed: strict validate, `check:openspec`, `check:naming`, and `check:docs`.
- **Open review round.** Plan review round 1 (task 1.3) was started with two independent lanes: one checking the plan against the source, one checking spec and governance fit. Both were stopped before they reported. No findings were received, and nothing from that round is recorded.
- **Next step.** Rerun plan review round 1, both lanes, against this commit. Fix and rereview until no material findings remain. Record every round in design Plan Review Evidence, commit signed, and then ask the owner for approval (task 1.4).

Status: drafted 2026-11-27. Plan review is recorded in design Plan Review Evidence. Apply waits on task 1.4. One contributor works at a time, and the orchestrator commits (design Decision 16). The write set is:
- `src/backend/Grimoire.GameRules/Compilation/**`
- `tests/Grimoire.GameRules.Tests/Compilation/**`
- two entries in `tests/Grimoire.GameRules.Tests/CodeSets/CodeSetCatalog.cs`
- `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogCardFactsAgreementTests.cs`
- `tests/Fixtures/catalog/card-facts-agreement/**`
- `src/catalog-seed/mtg/rules_support_manifest.jsonl`
- `docs/architecture.md` and `docs/development/development.md`
- `scripts/rules-coverage/data/**`, only if checkpoint 1 folds in a correction
- this change's directory

The archive also writes `openspec/specs/mtg-rules-capabilities/spec.md` by normal sync.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate compile-cards-from-oracle-text --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`
- [ ] 1.2 At apply, confirm `promote-rules-coverage-tracking` and `index-rules-tests-by-number` have archived. Read their synced requirements for the tracking data paths and the `[Rule]` attribute, and adjust this change's references to the synced names (design Decision 15)
- [ ] 1.3 Run independent plan review of the proposal, the delta, the design, and this ledger against the rules library, its tests, the committed seed, the archived roadmap, and decision records 0002 and 0005. Fix and rereview material findings until none remain, and record each round in design Plan Review Evidence
- [ ] 1.4 Get the owner's approval of the plan

## 2. Checkpoint 1 (Design Decision 14)

- [ ] 2.1 From the Implementation Evidence of entries 1 and 2, record each one's estimate, actual points, and commit count
- [ ] 2.2 Compute the structural ratio (actual over 8). Scale entries 4a, 4b, 5a, and 13, snap each to the Decision 8 scale with ties going up, and record the old and new estimates. Leave framework and mechanic efforts unchanged, because none has landed
- [ ] 2.3 Fold in the D5 and deck-map corrections that entries 1 and 2 recorded, under the tracking requirement: update `scripts/rules-coverage/data/`, rerun `rank` and `deck` twice with byte-identical output, and commit inputs, pins, and outputs together. Record "none" when there are none
- [ ] 2.4 Record the order of the follow-ups not yet proposed: the roadmap's order unless 2.3 moved a capability
- [ ] 2.5 Write the design's Re-Plan Checkpoint section from 2.1 to 2.4. Get an independent review of the checkpoint, and commit

## 3. Slice A: Seed Reader, Facts Agreement, Normalizer

- [ ] 3.1 Add `tests/Fixtures/catalog/card-facts-agreement/payloads.json` with about 12 print payloads copied unchanged from the committed seed (design Decision 11 lists the kinds), and `expected-facts.json` with their facts
- [ ] 3.2 Add `CatalogCardFactsAgreementTests` to the server integration test project. Map each payload through `CatalogDeckCards.Facts` and the import's face-name derivation, with no database, and compare with the expected facts
- [ ] 3.3 Add `Compilation/Seed/CatalogSeedReader` to the rules tests: streaming, Commander-legal filter, first print per Oracle ID, and agreement of every later print. Add `CatalogSeedReaderTests` over the same fixture, plus a test that reads the committed seed and finds 32,643 Commander-legal Oracle cards and no disagreeing prints, or the counts of the seed then committed
- [ ] 3.4 Add the normalizer, token classes, self references with printed forms, reminder removal, whitespace, and the offset map to `src/backend/Grimoire.GameRules/Compilation/`, all `internal` (design Decision 3). Add tests for each token class, every self-reference form, nested and unbalanced parentheses and braces, a character outside the classes, and offsets on text with reminder text and non-ASCII characters
- [ ] 3.5 Add the symbology test over `src/catalog-seed/mtg/symbology_seed.json` and the Commander-legal texts (design Decision 3, item 6)
- [ ] 3.6 Add `CompilationReasons` and `SupportTierReasons` with `All` sets, and list both in `CodeSetCatalog`. Reachability tests for members not yet produced land with the slice that produces them; until then the slice lists them in the reachability test's pending list with that slice named, and slice E removes the list
- [ ] 3.7 Run the library tests, the server integration test, and the architecture and purity tests. Get an independent implementation review of slice A, fix and rereview until no material findings remain, and commit

## 4. Slice B: Grammar Framework And Text Productions

- [ ] 4.1 Add templates, the closed slot set, the matcher (ordered, whole line, ambiguity without a winner), the renderer, and the round trip (design Decision 4)
- [ ] 4.2 Add the tree records with canonical encodings, the node kinds, the tree digest under `oracle-tree`, the grammar registry, the descriptor list, the grammar digest under `oracle-grammar`, and `ParserVersion = "oracle-parser-1"` (design Decisions 5 and 9)
- [ ] 4.3 Add the four productions and the keyword table (design Decision 6), confirming each capability identifier against the committed taxonomy
- [ ] 4.4 Add the goldens harness, `OracleGoldenTests`, and `GRIMOIRE_ORACLE_GOLDENS_WRITE=1`. Add one goldens file per production, each with at least three accepted cases from seed Oracle texts and at least one near miss (design Decision 10)
- [ ] 4.5 Add tests for unmapped lines, ambiguity between two test-only productions, recognized-not-lowerable keywords, a round-trip mismatch from a deliberately faulty test-only renderer, and equal results on recompiling
- [ ] 4.6 Get an independent implementation review of slice B, fix and rereview, and commit

## 5. Slice C: Characteristics, Lowering, Outcomes, Comparison

- [ ] 5.1 Add the three characteristic rules, the blocker table, the keyword-facts check, the layout and snapshot gates, and their goldens (design Decision 6)
- [ ] 5.2 Add lowering with the record order of design Decision 7, schema validation through `CapabilityBundle.FromCapabilities`, and the outcome rules of design Decision 8
- [ ] 5.3 Add the provider comparison (design Decision 12) and tests for each of its five categories on curated cards. Include one card from each pattern family and a basic land, each of which must compare `same`
- [ ] 5.4 Add a test that building a bundle after compiling the curated cards gives the same digest as building it without compiling
- [ ] 5.5 Get an independent implementation review of slice C, fix and rereview, and commit

## 6. Slice D: Engine Template Cases, Generated Scenarios, Tiers

- [ ] 6.1 Add `EngineTemplateCases` and their tests for the four productions and three rules (design Decision 10), each test method tagged with `[Rule]` for its capability's anchors. Add the test that every production and rule has at least one golden and one engine case
- [ ] 6.2 Add the generated scenario harness, the probe for each record kind, the payability check, and the double run. Add tests that produce each `scenario_*` reason
- [ ] 6.3 Add tier evaluation with `not_complete` and `template_untested`, sharing case runners with the tests
- [ ] 6.4 Get an independent implementation review of slice D, fix and rereview, and commit

## 7. Slice E: Support Manifest, Documentation, Evidence

- [ ] 7.1 Add the manifest builder, its canonical JSON Lines writer, `SupportManifestTests` with the three checks and their messages, the shared one-per-run regeneration, the writer guard of design Decision 9, and the summary (design Decision 12). Add tests that produce the seed-mismatch, version-mismatch, and writer-guard failures over a small synthetic seed
- [ ] 7.2 Remove the pending reachability list of task 3.6, and confirm every member of both reason sets is produced by a test
- [ ] 7.3 Regenerate `src/catalog-seed/mtg/rules_support_manifest.jsonl` twice, confirm the bytes are identical, and commit it
- [ ] 7.4 Record the catalog-wide evidence in design Implementation Evidence (design Decision 17):
  - outcome, tier, and comparison counts;
  - the top 20 blockers;
  - the full `records_differ` and `provider_only` lists;
  - the outcomes of the 48 walk-fixture cards;
  - manifest size and row count;
  - the Release wall time of `SupportManifestTests` and of the scenarios
- [ ] 7.5 Run `pnpm validate`, including the stack tests, `verify`'s seed-directory hash in the validate stack, and the catalog seed tests, and confirm they accept the extra file. Confirm the 24 walks, snapshot contract tests, and `PublicSurface.txt` are unchanged
- [ ] 7.6 Draw the samples of design Decision 13 for the four productions and three rules. Run an independent review lane over them, record each table with verdicts, and fix any misread before continuing
- [ ] 7.7 Run the explicit performance command and record p95 values with machine load
- [ ] 7.8 Record two lists in Implementation Evidence for checkpoint 2:
  - for each no-capability blocker, the number of cards that are otherwise Complete;
  - for every D5 staple and milestone-deck card with no unmapped line, its parser-derived blocking capabilities against D5's `requires`, with differences listed
- [ ] 7.9 Update the rules-library paragraph of `docs/architecture.md` (the compiler in shadow mode, the manifest, and that nothing grants support). Update `docs/development/development.md`: the goldens and manifest regeneration commands, and a step in Regenerating The Seed Bundle to regenerate the manifest after replacing the bundle
- [ ] 7.10 Fill the eight evidence items of design Decision 17. Get an independent implementation review of slice E, fix and rereview, and commit

## 8. Implementation Closeout

- [ ] 8.1 Run independent implementation and evidence review of the whole change against the delta, the design, and the evidence. Fix and rereview until no material findings remain, and record the closeout
- [ ] 8.2 Get the owner's approval of the evidence and the sample tables
- [ ] 8.3 Archive with normal spec sync after validation, and commit the archive move and main-spec change together
