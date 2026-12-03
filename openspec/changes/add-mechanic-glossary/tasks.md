Status: drafted 2026-12-01; reconciled with 4a and with the archived `report-engine-coverage` on 2026-12-02, with plan review rerun and checkpoint 3 run (design Apply Preflight, Re-Plan Checkpoint, and Plan Review Evidence). Approved by the Repository Owner on 2026-12-02 (task 1.4); building on `change/add-mechanic-glossary/1`. Sequenced after 4a and `report-engine-coverage`, and carrying checkpoint 3 (design Decision 17).

Rules for every slice:
- Write sets are in design Decision 15 and `write-set.json` (phase `planned`). The archive also writes the six main specs this change touches and decision records 0002 and 0006.
- Tests use synthetic rules text only.
- No agent or CI job fetches rules from Wizards' sites, and no slice touches the `grimoire-app` Compose project.
- Before each slice commit, run `pnpm validate` and `pnpm check:naming`. Commit the slice's code, evidence, and ticked tasks together, unsigned.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate add-mechanic-glossary --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `pnpm check:naming` (all pass, 2026-12-02)
- [x] 1.2 When 4a and `report-engine-coverage` have archived, read their synced main specs and code. If either did not archive, stop for the orchestrator. Then:
  - confirm that `KeywordEntry` carries a capability list (design Decision 2), and that production descriptors carry `keywordFacts`;
  - confirm the snapshot, embedded taxonomy with rule anchors, and `IRulesSupportReads` that `ICatalogMechanicSupport` builds on (design Decision 7), and record the result there;
  - check the "Catalog Read Feature" delta, which already carries that change's drafted text, against the synced text, and fix any difference;
  - check which slices of `adopt-independent-change-conventions` have merged, and revise this plan's registration steps and write set as design Decision 15 says.

  Done 2026-12-02 (design Apply Preflight): the 4a half at `3e66cc33`, and the coverage half at `df932806`. The coverage half found that the taxonomy reader needs the `present` flag and order (slice C), that the contract implementation belongs in the existing `PlaytestSupport` area, and one phrase of "Catalog Read Feature" to resync. No conventions slice has merged.
- [x] 1.3 Run independent plan review against the rules library, the `Playtesting` and `Catalog` features, the frontend, the main specs, and `docs/decisions/decision-index.md`. The review covers the proposal, the six deltas, the design (including the estimate, rescaled to 21 at checkpoint 3), this ledger, and decision records 0002 and 0006. Fix and rereview material findings until none remain, and record each round and the no-further-material-feedback closeout in design Plan Review Evidence. Rounds 4 to 6 ran on 2026-12-02 after the 4a reconciliation, and round 7, the closing rereview of the coverage-dependent parts, after `report-engine-coverage` archived
- [x] 1.4 Get the Repository Owner's approval of the plan and commit it (approved 2026-12-02, design Plan Review Evidence, "Owner Approval")

## 2. Checkpoint 3 (Design Decision 17)

Run on 2026-12-02 before task 1.4, at the orchestrator's request, so the owner approves the plan and the checkpoint together.

- [x] 2.1 From the Implementation Evidence of 4a and `report-engine-coverage`, record each one's kind, estimate, actual points, and commit count (4a 9 to 21 in 10 commits; `report-engine-coverage` 8 to 13 in 11)
- [x] 2.2 Compute the structural ratio over entries 1, 2, 3, 4a, and `report-engine-coverage` (estimated at 8 by 4a's Decision 13). Scale and snap entries 4b, 5a, 13, and this change to the Decision 8 scale with ties going up, and record old and new estimates. Record the framework ratio from entry 4 without applying it, because only one framework entry has landed (structural 55 / 38 ≈ 1.45: 4b 5 to 8, 5a 8 to 13, 13 5 to 8, this change 13 to 21)
- [x] 2.3 Confirm which mapping corrections 4a and `report-engine-coverage` recorded, and record the roadmap's corrected cumulative Staples column from 4a's slice D tracking refresh (4a Re-Plan Checkpoint, "Rank moves"). Rerun `rank` and `deck` twice:
  - with corrections, commit inputs, pins, and outputs together under the tracking requirement;
  - with none, confirm both runs match the committed outputs and record "none".

  Done: none; both runs match, and the corrected column reads 83 for entries 1 to 5a and is unchanged from entry 6.
- [x] 2.4 Record the order of follow-ups not yet proposed: 4b, 5, then 5a (checkpoint 4), then entry 6 onward with the renumbered carriers, unless 2.3 moved a capability
- [x] 2.5 Record the carried items:
  - 800.4a carried to entry 21;
  - the local Release wall time of the full backend test run and of `SupportManifestTests`;
  - the 82 figure as 4b's staple target, beside the Covered and Verified staple counts 4a measured.
- [x] 2.6 Update the design's Re-Plan Checkpoint section from 2.1 to 2.5 with the run's commit
- [x] 2.7 Run `pnpm check:naming` and `pnpm run check:openspec`. Get an independent review of the checkpoint, and commit

## 3. Slice A: Rules Library

- [x] 3.1 Extend `RulesetRuleEntry` with `Body` and `Examples`, and `RulesetStructureParser` with text, continuation-line, and example capture, the table-of-contents skip, first remaining occurrence, the cut after the last subrule, and version `structural-v2` (design Decision 4). Keep entry digests unchanged. Add `tests/Fixtures/glossary/rules-edition.txt`, `rules-edition-renumbered.txt`, and the no-table-of-contents fixture (design Decision 13), and parser tests on them for:
  - text, continuation lines, and examples;
  - blank lines dropped;
  - the table-of-contents skip;
  - lines and numbered senses after the last subrule dropped;
  - a file with no table of contents, and one with no subrule at all (nothing skipped or cut);
  - the version.
- [x] 3.2 In the same commit, update the tests that read the parser's version or output: `RulesetStructureParserTests`, `LocalRulesAnchorCheckLogicTests`, and in `RulesIngestPostgreSqlTests.cs` the version assertion and `ARepeatedRuleNumberKeepsItsFirstLine`, rewritten as `TableOfContentsLinesYieldToTheRulesBody` (numbers `[100, 100.1, 100.1a, 903, 903.1]` at order positions `[4, 5, 6, 7, 8]`). Update the `LocalRulesAnchorCheck` comment and grouping for one entry per number (design Decision 4). Run the local anchor check on the owner's local edition before and after the bump, and record, as numbers and digests only, that missing-number lines are identical, with an explanation for each changed entry count or diff status
- [x] 3.3 Add `Glossary/MechanicKind.cs`, the other glossary enums, and `Glossary/GlossaryNames.cs` with a public `NameOf` per enum (design Decision 2), and `Glossary/KeywordAliases.cs` seeded from the drift check's candidate report over the committed seed (design Decision 2). Commit no rule number or rule text, and stop for the owner if the local file is missing
- [x] 3.4 Add `KeywordAliasTests`, `SeedKeywords` (every Oracle card of the committed seed), and the explicit `GlossaryDriftCheck` under `tests/Grimoire.GameRules.Tests/Glossary/`. Run the drift check on the local edition, and record its result in design Implementation Evidence as numbers, IDs, and seed keyword names
- [x] 3.5 Add `Glossary/MechanicGlossary.cs` with `Build` and `Search` (design Decisions 2, 5, and 8). Add tests on synthetic editions and synthetic alias and keyword-table inputs for:
  - derivation, kinds, and general rules excluded;
  - identifiers and clashes, identifiers kept across renumbering, and duplicates;
  - subtree order and depth, with continuation lines in the text;
  - capabilities from the table and from anchors, and parser recognition;
  - keyword casing that differs between the rule name, the keyword table, and a catalog keyword;
  - parser recognition from a production's `keywordFacts`, a non-lowerable table entry, a lowerable entry with no capability, and the generic keyword node only;
  - every engine status, including `no_capability_needed`;
  - every match kind and the ordering;
  - determinism.
- [x] 3.6 Update `PublicSurface.txt` and any purity list under `tests/Grimoire.GameRules.Tests/Architecture/` the new files need, and run the library test project
- [x] 3.7 Independent implementation review of slice A, recorded in design Implementation Evidence. Fix and rereview until no material findings remain, then commit

## 4. Slice B: Rule Text Persistence And Ingest

- [x] 4.1 Add `RulesTextShape.v1.json`, `RulesTextShapeDdl.cs`, `RulesTextShape.cs`, and `RulesTextShapeStep.cs` at `MigrationStepOrder.RulesTextShape = 950` (design Decision 4), with:
  - preflight and create-or-verify;
  - the `rules_text` stamp and the grant list;
  - owned-table registration and privilege facts.

  Register the step and its owned table inside `AddRulesShapeStep`, beside the rules shape step. Then add the `RuleTextRow` mapping to `PlaytestingDbContext` and the `rules_text` availability probe, as an init-only `RulesText` member of `PlaytestingAvailability`. In the same commit:
  - add `mtg_rule_texts` to the Playtesting table pin in `ArchitectureBoundaryTests.cs`;
  - in `PostgreSqlFixture.cs`, run `RulesTextShapeDdl.CreateSql` in `ApplyMigrationsDirectlyAsync` after the rules shape DDL, and add the `SELECT, INSERT` grant on `mtg_rule_texts` in `GrantWebPrivilegesAsync`;
  - add the rules text shape's table to the owned-table list in `PersistencePostgreSqlTests.cs`;
  - make `MigrateWithoutRulesStepAsync` in `DecksPersistenceTestSupport.cs` remove the rules text step and its table too;
  - add the rules text shape's table to the platform-facts owned list in `CatalogShapePostgreSqlTests.cs`;
  - set `RulesText` explicitly on every `PlaytestingAvailabilityProbe` path, with a test that a mismatched marker gives `absent`, and update `PlaytestingAvailabilityPostgreSqlTests`' whole-record assertions and its shape-row theory for `RulesText`;
  - make the tests that drop `mtg_rulesets` (`RulesShapePostgreSqlTests`, `PlaytestingAvailabilityPostgreSqlTests`, `PlaytestRulesetReaderPostgreSqlTests`) handle `mtg_rule_texts` (design Decision 4)
- [x] 4.2 Make `rules-ingest --file` store one text row per stored entry in the same transaction, and `--url` store none. Fill in the text of a completed text-less ruleset whose SHA-256 and parser version match a `--file` source, and refuse every other match as a duplicate, mapping a unique violation on `mtg_rule_texts_ruleset_id_number_index` from a concurrent fill-in to the duplicate exit `2`. Check text storability, and require the `rules_text` shape (exit `3`). Keep every message and diagnostic event free of rule bodies and examples
- [x] 4.3 In `DiagnosticEvents.Playtesting.cs`, add events 2174 to 2177 for the rules text shape step, add the text-row count and `text_added` outcome to event 2180, update the block comment, and extend `DiagnosticEventRegistryTests` (design Decision 4)
- [x] 4.4 Add integration tests:
  - shape: clean create, adding the table to an existing v1 rules database with rows, verify without DDL, mismatch and partial refusal, ownership, name and type collisions, grants, the excess-privilege fact;
  - ingest: text, continuation lines, and examples, the table-of-contents skip through the real command, `--url` through a local stub storing no text, a later `--file` of the same bytes filling in text, two concurrent fill-ins (one exits `0`, one `2`), re-ingest of a `structural-v1` source, duplicates, failed and unstorable sources, exit `3` without the shape;
  - captured output and logs holding no fixture rule body or example;
  - `OnlyTheRulesShapeGatesRulesIngest` renamed and its summary rewritten, because `rules_text` now gates ingest too.
- [x] 4.5 Independent implementation review of slice B, recorded in design Implementation Evidence. Fix and rereview until no material findings remain, then commit

## 5. Slice C: Catalog Keyword Filter And Contract

- [x] 5.1 Bind `keywords[]` and plain `keywords` in `CatalogParameterBinder`. Add the per-import keyword spelling cache (scoped to `game = 'mtg'` and `provider = 'scryfall'`), the .NET keyword-equality expansion, and the exact keyword predicate to catalog search (design Decision 10), and carry keywords through both catalog transports
- [x] 5.2 Add `ICatalogMechanicSupport` in `Contracts/PlaytestCatalogMechanics.cs` (design Decision 7), implemented in `Internal/PlaytestSupport/CatalogMechanicSupport.cs` and registered in `AddCatalogPlaytestSupport`. Extend `CapabilityTaxonomy` to keep each capability's `present` flag and the file's order, leaving its existing members unchanged. Put the tests in `tests/Grimoire.Server.IntegrationTests/Catalog/PlaytestSupport/CatalogMechanicSupport*`. The contract has:
  - `KeywordCardsAsync`, tested to give the same total and first concepts as the list's first page for the fixture catalog, plus the not-ready test;
  - `CapabilityPresence`, with rule anchors, in taxonomy order;
  - `KeywordCoverageAsync`, which checks catalog readiness before `IRulesSupportReads`, tested for union counting with differing letter case, awaiting the shared snapshot build, and `unavailable` for a missing manifest, a remembered build failure, a catalog that is not `available`, and a `42501` read.
- [x] 5.3 Add catalog tests for any-match, exact match, case differences, a synthetic keyword with an uppercase non-ASCII letter, and combination with other filters. Update the search-parameter pin in `PublicOpenApiDocumentTests.cs` and the positional search records in `CatalogReadSqlShapeTests.cs` and `PersistencePostgreSqlTests.cs`. Regenerate both OpenAPI documents and the browser schema
- [x] 5.4 Add "Keyword" chips to the catalog list route, carry keywords through back-to-search and print-family links, and extend the catalog browser journey
- [x] 5.5 On the validate stack, measure keyword browse p95 against the same browse without the filter, and record it. Stop for the owner if the keyword browse is more than twice as slow
- [x] 5.6 Independent implementation review of slice C, recorded in design Implementation Evidence. Fix and rereview until no material findings remain, then commit

## 6. Slice D: Glossary Service And Browser Routes

- [ ] 6.1 Add `Playtesting/Internal/Glossary/` with `GlossaryReadService` and its cache (design Decision 8), and `GlossaryRepresentations.cs` (design Decision 11)
- [ ] 6.2 Add `GlossaryEndpoints` with the two session routes (design Decision 9), mapped in `Playtesting/Internal/PlaytestingModule.cs`, and the `mechanic-not-found` problem type in `Internal/Glossary/GlossaryProblems.cs`. Map nothing under `/api/v1`
- [ ] 6.3 Add integration tests:
  - every rules state, including `no_text` after a URL ingest, coverage unavailable, and catalog not ready;
  - session refusal, and a bearer token without a session refused;
  - `400` for each invalid input, and `404` for unknown and malformed identifiers;
  - read-only statements, and no query against `mtg_rule_texts` while its shape is unavailable;
  - no glossary route under `/api/v1`, and no glossary operation in the public OpenAPI document.
- [ ] 6.4 Regenerate the application OpenAPI document and the browser schema (`src/frontend/src/api/generated/schema.ts`). Extend the architecture tests: `Glossary` in `PlaytestingInternalAreas`, `Playtesting` uses only published `Catalog` contracts, and `Catalog` references nothing from `Playtesting`
- [ ] 6.5 Independent implementation review of slice D, recorded in design Implementation Evidence. Fix and rereview until no material findings remain, then commit

## 7. Slice E: Frontend Glossary

- [ ] 7.1 Add the adapter functions and query hooks, the `glossary` feature and its routes, and the header link (design Decision 12). Register the entrypoint in the lint rule's list in `src/frontend/eslint.config.js` and in `src/frontend/scripts/check-boundaries.mjs`, add "Glossary" to the Primary Navigation list `src/frontend/src/app/admin.test.ts` pins, add the `mechanic-not-found` kind with a case in `src/frontend/src/api/problem.test.ts`, and add the `glossary` group to `src/frontend/scripts/check-bundle-budgets.mjs` at 40 KiB gzip
- [ ] 7.2 Build the list and detail views with every state of the "Mechanic Glossary Experience" requirement, URL state with debounce and replace (the URL's `status` sent as `engine_status`), the "No engine support needed" label, examples shown without their stored `Example:` prefix under one "Example" label, text-only rendering, and the phone-width layout
- [ ] 7.3 Add browser tests:
  - frontend unit tests;
  - a 702 keyword rule in the e2e rules fixture, named after a keyword in `tests/Fixtures/catalog/catalog.v1.data.sql` (such as `Flying`), with placeholder subrule and example text, inserted before `903.` so the cut after the last subrule keeps its example;
  - `glossary.e2e.ts` on the `playtest` e2e server, which ingests that fixture, with the `no_ruleset` state on the `available` e2e server, which has no ruleset;
  - both routes and their states in a new `glossary-accessibility.e2e.ts`, like `playtest-accessibility.e2e.ts`, served by the `playtest` e2e server, at 390 and 1440 pixels in the matrix's three color schemes: light, dark, and a stored choice that contradicts the operating system setting;
  - no catalog fixture row added, so the e2e fixture support manifest is unchanged (design Decision 13).
- [ ] 7.4 Independent implementation review of slice E, recorded in design Implementation Evidence. Fix and rereview until no material findings remain, then commit

## 8. Slice F: Documentation And Evidence (Orchestrator)

- [ ] 8.1 Update `README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, and `scripts/rules-coverage/README.md` as design Decision 14 lists, and run `pnpm run check:docs`
- [ ] 8.2 Record in design Implementation Evidence, using numbers, IDs, and digests only:
  - the drift check and the local anchor check on the owner's local edition;
  - glossary list and detail p95, warm and on the first request after a start;
  - the keyword browse p95;
  - the area 15 per-change items of design Decision 17.
- [ ] 8.3 Map every added and modified requirement and scenario to a passing test in design Implementation Evidence
- [ ] 8.4 Run `pnpm validate` and `pnpm check:naming`
- [ ] 8.5 Independent implementation and evidence review across all slices, recorded in design Implementation Evidence. Fix and rereview until no material findings remain, then commit

## 9. Archive

- [ ] 9.1 Rebase on the current main specs. If any of the six touched main specs changed since approval, reconcile the delta, then rerun strict validation and `pnpm run check:openspec`
- [ ] 9.2 Rehearse the archive in a throwaway worktree
- [ ] 9.3 Archive with normal spec sync. In the same commit:
  - update decision records 0002 and 0006 and the decision index as design Decision 1 states;
  - change `scripts/rules-coverage/README.md`'s citation of 0002 to 0006, saying the data holds no rule bodies or examples;
  - rerun the governance and documentation checks;
  - commit the archive move, the main-spec changes, and the record updates together.
- [ ] 9.4 Tell the owner the two post-merge steps for the `grimoire-app` project:
  - run `migrate`;
  - run `pnpm rules:ingest --file <name> --rules-version <version> --effective-date <date>` on the hand-downloaded rules file, repeating the version and date given at the first ingest. Playtest sessions started afterwards record a new snapshot digest.
