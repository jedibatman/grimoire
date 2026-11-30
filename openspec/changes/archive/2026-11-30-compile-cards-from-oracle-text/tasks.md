**Status 2026-11-30: complete and archived with spec sync (task 8.3), after the owner approved the evidence and sample tables (task 8.2).**
- **Done.** Plan review (task 1.3) ran four rounds on 2026-11-30, recorded in design Plan Review Evidence. Rounds 1 to 3 found material defects that were fixed and committed; round 4 found none. Strict validate, `check:openspec`, `check:naming`, and `check:docs` pass.
- **Approved.** On 2026-11-30 the owner approved the plan as planned, including both flagged choices: the structural ratio is applied at checkpoint 1 (design Decision 14), and samples are checked by a subagent lane with owner sign-off at task 8.2 (design Decision 13).
- **Built.** Checkpoint 1 and slices A to E are committed, each after an independent implementation review recorded in design Slice Reviews; the closeout review (task 8.1) found no material finding.
- **Evidence approved.** On 2026-11-30 the owner approved the evidence and the [reviewed samples](samples/reviewed-samples.md), relayed by the orchestrator, after seeing the flags: the manifest size against its estimate, no staple covered against 82 predicted, the gaps left for entry 4a, the missing manifest step in the rules-coverage Seed Refresh steps, and the CI durations owed to checkpoint 2.

Status: drafted 2026-11-27; plan review closed 2026-11-30 and recorded in design Plan Review Evidence. The owner approved the plan on 2026-11-30 (task 1.4). One contributor works at a time, and the orchestrator commits (design Decision 16). The write set is:
- `src/backend/Grimoire.GameRules/Compilation/**`
- `tests/Grimoire.GameRules.Tests/Compilation/**`
- `tests/Grimoire.GameRules.Tests/CodeSets/CodeSetCatalog.cs`: two `CodeSet` entries and temporary `KnownUnproduced` staging entries
- `tests/Grimoire.GameRules.Tests/Engine/Foundation/FoundationRecordTests.cs`: the two sets in its hand-written list
- `tests/Grimoire.GameRules.Tests/Architecture/PurityRules.cs`, only if the compiler needs a framework type the allowlist lacks
- `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogCardFactsAgreementTests.cs`
- `tests/Fixtures/catalog/card-facts-agreement/**`
- `src/catalog-seed/mtg/rules_support_manifest.jsonl`
- `docs/architecture.md` and `docs/development/development.md`
- `scripts/stack/stack.test.mjs`: the seed file list it pins gains the manifest (found by task 7.5)
- `scripts/rules-coverage/data/**`, only if checkpoint 1 folds in a correction
- this change's directory

The archive also writes `openspec/specs/mtg-rules-capabilities/spec.md` by normal sync.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate compile-cards-from-oracle-text --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`
- [x] 1.2 At apply, confirm `promote-rules-coverage-tracking` and `index-rules-tests-by-number` have archived. Read their synced requirements for the tracking data paths and the `[Rule]` attribute, and adjust this change's references to the synced names. Diff this delta's two MODIFIED blocks against the synced main text and carry any new wording into them (design Decision 15)
- [x] 1.3 Run independent plan review of the proposal, the delta, the design, and this ledger against the rules library, its tests, the committed seed, the archived roadmap, and decision records 0002 and 0005. Fix and rereview material findings until none remain, and record each round in design Plan Review Evidence
- [x] 1.4 Get the owner's approval of the plan, including the structural-ratio extension of design Decision 14 and the sample-review departure of design Decision 13

## 2. Checkpoint 1 (Design Decision 14)

- [x] 2.1 From the Implementation Evidence of entries 1 and 2, record each one's estimate, actual points, and commit count
- [x] 2.2 Compute the structural ratio (actual over 8). If the owner approved the extension at task 1.4, scale entries 4a, 4b, 5a, and 13, snap each to the roadmap's Decision 8 scale (1, 2, 3, 5, 8, 13, 21) with ties going up, and record the old and new estimates; otherwise record the ratio only. Leave framework and mechanic efforts unchanged, because none has landed
- [x] 2.3 Fold in the D5 and deck-map corrections that entries 1 and 2 recorded, under the tracking requirement, by updating `scripts/rules-coverage/data/`. Rerun `rank` and `deck` twice with byte-identical output in either case. With corrections, commit inputs, pins, and outputs together; with none, confirm the reruns match the committed outputs and record "none"
- [x] 2.4 Record the order of the follow-ups not yet proposed: the roadmap's order unless 2.3 moved a capability
- [x] 2.5 Write the design's Re-Plan Checkpoint section from 2.1 to 2.4, and record the local Release wall time of the full backend test run before slice A (design Decision 17). Run `pnpm check:naming` and `pnpm run check:openspec`. Get an independent review of the checkpoint, and commit

## 3. Slice A: Seed Reader, Facts Agreement, Normalizer

- [x] 3.1 Add `tests/Fixtures/catalog/card-facts-agreement/payloads.json` with about 12 print payloads copied unchanged from the committed seed (design Decision 11 lists the kinds), and `expected-facts.json` with their facts
- [x] 3.2 Add `CatalogCardFactsAgreementTests` to the server integration test project. Map each payload through `CatalogDeckCards.Facts`, and derive face names through `CatalogPrintNormalizer.Normalize(...).FaceNames`, with no database, and compare with the expected facts
- [x] 3.3 Add `Compilation/Seed/CatalogSeedReader` to the rules tests: streaming, skipping prints without a top-level `oracle_id`, Commander-legal filter, first print per Oracle ID, and agreement of every later print on the fact fields and `legalities.commander` (design Decision 11). Add `CatalogSeedReaderTests` over the same fixture, plus a test that reads the committed seed, finds no disagreeing prints, and finds as many Commander-legal cards as the committed manifest header's `cards` count (until slice E writes the manifest, the test asserts 32,643; task 7.3 switches it once the file exists)
- [x] 3.4 Add the normalizer, token classes, self references with printed forms and possessive endings, reminder removal, whitespace, and the offset map to `src/backend/Grimoire.GameRules/Compilation/`, all `internal` (design Decision 3). Its input is the stored facts text, not the snapshot's trimmed text. Add tests for each token class, every self-reference form, possessives, accented letters, loyalty costs, unsigned power and toughness, a character of the `other` class such as a superscript digit, nested and unbalanced parentheses and braces, a control character, and offsets on text with reminder text, leading or trailing spaces on a line, and non-ASCII characters
- [x] 3.5 Add the symbology test over `src/catalog-seed/mtg/symbology_seed.json` and the Commander-legal texts (design Decision 3, item 6)
- [x] 3.6 Add `CompilationReasons` and `SupportTierReasons` with `All` sets to the library, list both in `CodeSetCatalog.All` and in `FoundationRecordTests`' hand-written list, and add the emission site and producing test of each member slice A produces (`malformed_text`). List every other member in `CodeSetCatalog.KnownUnproduced` with a comment naming the slice that produces it (design Decision 8)
- [x] 3.7 Run the library tests, the server integration test, the architecture and purity tests, `pnpm check:naming`, and `pnpm run check:openspec`. Get an independent implementation review of slice A, fix and rereview until no material findings remain, and commit

## 4. Slice B: Grammar Framework And Text Productions

- [x] 4.1 Add templates with literals in printed case, the closed slot set, the matcher (ordered, whole line, ambiguity without a winner), the renderer, and the round trip (design Decision 4)
- [x] 4.2 Add the tree records with canonical encodings, the node kinds, the tree digest through `CanonicalHash.OfRecord` under `oracle-tree`, the static grammar registry with a closed lowering-kind enumeration and no stored delegates, the descriptor record, the grammar digest under `oracle-grammar`, the text digest under `oracle-text`, the input digest under `oracle-input`, and `ParserVersion = "oracle-parser-1"` (design Decisions 4, 5, and 9)
- [x] 4.3 Add the four productions and the keyword table (design Decision 6), with a test that reads the committed taxonomy and finds every capability identifier the grammar registry names, whatever it holds at the time; task 5.1's rules and blocker table join it automatically. The `pt_change` slot keeps its printed text
- [x] 4.4 Add the goldens harness, `OracleGoldenTests`, and `GRIMOIRE_ORACLE_GOLDENS_WRITE=1`. Add one goldens file per production, each with at least three accepted cases from seed Oracle texts and at least one near miss (design Decision 10)
- [x] 4.5 Emit `unmapped_span`, `ambiguous_production`, `not_lowerable`, and `round_trip_mismatch` from the matcher and round trip as card reasons (slice C adds the outcome rules over them). Add tests for unmapped lines, ambiguity between two test-only productions, recognized-not-lowerable keywords (including "has haste" on an Aura), signed-zero `pt_change` round trips, a round-trip mismatch from a deliberately faulty test-only renderer, and equal results on recompiling. Remove the `KnownUnproduced` entries this slice produces
- [x] 4.6 Run `pnpm check:naming` and `pnpm run check:openspec`. Get an independent implementation review of slice B, fix and rereview, and commit

## 5. Slice C: Characteristics, Lowering, Outcomes, Comparison

- [x] 5.1 Add the three characteristic rules with their capabilities, the blocker table with its default `card_type:<type>` row, the keyword-facts check, the layout and snapshot gates, and their goldens (design Decision 6). Extend task 4.3's taxonomy test to the blocker table's capabilities. The basic-land goldens include Wastes and Snow-Covered Wastes round-tripping `{T}: Add {C}.`
- [x] 5.2 Add lowering with the record order of design Decision 7, schema validation through `CapabilityBundle.FromCapabilities`, and the outcome rules of design Decision 8
- [x] 5.3 Add the provider comparison (design Decision 12) and tests for each of its five categories on curated cards. Include one card from each pattern family, a basic land, and Wastes, each of which must compare `same`
- [x] 5.4 Add a test that building a bundle after compiling the curated cards gives the same digest as building it without compiling. Remove the `KnownUnproduced` entries this slice produces
- [x] 5.5 Run `pnpm check:naming` and `pnpm run check:openspec`. Get an independent implementation review of slice C, fix and rereview, and commit

## 6. Slice D: Engine Template Cases, Generated Scenarios, Tiers

- [x] 6.1 Add `EngineTemplateCases` and their tests for the four productions and three rules (design Decision 10), each test method tagged with `[Rule]` for its capability's anchors. Add the test that every production and rule has at least one golden and one engine case, and the reflection test that each registered case's method declares every anchor of its capability
- [x] 6.2 Add the generated scenario harness: synthetic colored and colorless mana sources activated through `activate_mana_ability` before the cast, the Aura target choice, the hand baseline after the cast, the probe for each record kind, the payability check, and the double run, reporting a `GeneratedScenarioResult`. Add tests that produce each result
- [x] 6.3 Add `GeneratedScenarioResult` and `SupportTiers.Evaluate` to the library, emitting every `SupportTierReasons` member, sharing case runners with the tests. Add tests that produce each tier reason, and remove the `KnownUnproduced` entries this slice produces
- [x] 6.4 Run `pnpm check:naming` and `pnpm run check:openspec`. Get an independent implementation review of slice D, fix and rereview, and commit

## 7. Slice E: Support Manifest, Documentation, Evidence

- [x] 7.1 Add the manifest builder, its canonical JSON Lines writer, `SupportManifestTests` with the three checks and their messages, the shared one-per-run regeneration, the writer guard of design Decision 9 keyed on the input digest, and the summary (design Decision 12). Add tests over a small synthetic seed that produce the seed-mismatch, version-mismatch, and writer-guard failures, and one where changed keywords with unchanged text regenerate without a guard failure. Task 7.3 switches task 3.3's count test to the header's `cards` count
- [x] 7.2 Confirm `CodeSetCatalog.KnownUnproduced` is empty again and every member of both reason sets has a library emission site and a producing test
- [x] 7.3 Regenerate the manifest without committing it. Draw the samples of design Decision 13 from it for the four productions and three rules, run an independent review lane over them, and record each table with verdicts. If a misread is found, fix it, regenerate, and redraw and rereview. Then regenerate `src/catalog-seed/mtg/rules_support_manifest.jsonl` twice, confirm the bytes are identical, switch task 3.3's count test to the header's `cards` count, and stage both; it is committed with slice E at task 7.9
- [x] 7.4 Record the catalog-wide evidence in design Implementation Evidence (design Decision 17):
  - outcome, tier, and comparison counts;
  - the top 20 blockers;
  - the full `records_differ` and `provider_only` lists;
  - the outcomes of the 48 walk-fixture cards;
  - manifest size and row count;
  - the Release wall time of `SupportManifestTests` and of the scenarios;
  - the local Release wall time of the full backend test run after slice E, against task 2.5's figure (task 8.1 adds the CI figures)
- [x] 7.5 Run `pnpm validate`, including the stack tests, `verify`'s seed-directory hash in the validate stack, and the catalog seed tests, and confirm they accept the extra file. Confirm the 24 walks, snapshot contract tests, and `PublicSurface.txt` are unchanged. If a fix is needed after task 7.3, redo tasks 7.3 to 7.5
- [x] 7.6 Run the explicit performance command and record p95 values with machine load
- [x] 7.7 Record two lists in Implementation Evidence for checkpoint 2:
  - for each no-capability blocker, the number of cards that are otherwise Complete;
  - for every D5 staple and milestone-deck card with no unmapped line, its parser-derived blocking capabilities against D5's `requires`, with differences listed
- [x] 7.8 Update the rules-library paragraph of `docs/architecture.md` (the compiler in shadow mode, the manifest, and that nothing grants support), and its `src/catalog-seed/mtg` line, which now also holds the derived manifest. Update `docs/development/development.md`: the goldens and manifest regeneration commands, and a step in Regenerating The Seed Bundle to regenerate the manifest after replacing the bundle
- [x] 7.9 Fill the eight evidence items of design Decision 17. Run `pnpm check:naming` and `pnpm run check:openspec`. Get an independent implementation review of slice E, fix and rereview, and commit

## 8. Implementation Closeout

- [x] 8.1 Add the CI step durations of design Decision 17, or flag them as owed to checkpoint 2. Run independent implementation and evidence review of the whole change against the delta, the design, and the evidence. Fix and rereview until no material findings remain, and record the closeout
- [x] 8.2 Get the owner's approval of the evidence and the sample tables
- [x] 8.3 Archive with normal spec sync after strict validation, `pnpm check:naming`, and `pnpm run check:openspec`, and commit the archive move and main-spec change together
