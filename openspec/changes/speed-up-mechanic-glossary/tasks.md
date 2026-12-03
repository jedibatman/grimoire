Status: approved 2026-12-03. Plan review closed after four rounds (design, Plan Review Evidence), and the Repository Owner approved the plan the same day. Slice A is merged. Slice C is built and stopped at its 4,000 ms build-time check for the owner's decision.

Rules for every slice:
- **Branches and claims.** Write sets are in design Decision 9; `write-set.json` holds their union in phase `planned`. One contributor builds the slices in the order A, C, B, D, each on `change/speed-up-mechanic-glossary/<a|c|b|d>` cut from `main`, merging `main` in, never rebasing. The orchestrator widens the claim to each slice's files with `pnpm change:claim` before the slice starts, merges it, and narrows the claim back to nothing.
- **Stacks.** Use only `grimoire-validate`, never `grimoire-app`. Never force the validate-profile lock. An evidence run follows the slice's `pnpm validate`, which wipes the validate volumes, and redoes the setup of design Decision 6 first.
- **Rules text.** Commit no Comprehensive Rules text. Copy the owner's edition into the worktree's ignored `.tmp/catalog-imports/`, never stage it, and never print rule text.
- **Before each slice commit.** Run `pnpm validate`, `pnpm check:naming` and `pnpm check:write-set`. Commit the slice's code, evidence and ticked tasks together, unsigned.

## 1. Plan Approval

- [x] 1.1 Run `pnpm exec openspec validate speed-up-mechanic-glossary --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming` and `git diff --check`
- [x] 1.2 Complete independent plan review until no material feedback remains, recorded in the design's Plan Review Evidence
- [x] 1.3 The Repository Owner approves the plan through the orchestrator. Record the date and the answer to design Open Decision 1 (2026-12-03: approved; coverage keeps blocking)
- [x] 1.4 The orchestrator lands the plan on `main`, sets `write-set.json` to `building` with slice A's files, and claims it with `pnpm change:claim speed-up-mechanic-glossary`

## 2. Slice A: Glossary Perf Client And Baseline

- [x] 2.1 Add `scripts/perf/glossary/perf.mjs`, `workloads.json` and `lib/` (plan and guards, workloads, verdicts) as design Decision 6 describes:
  - the project, origin, output and limit guards;
  - the validate-profile lock, with an inherited token accepted;
  - the load ceiling;
  - the read-only fixture check (over HTTP, as built; design Decision 6);
  - mechanic ids from the list, and `flying` fixed for `first-detail`;
  - the house latency shape;
  - the restart rounds;
  - `docker logs --since` for the `1510` times
- [x] 2.2 Add `scripts/perf/glossary/glossary-perf.test.mjs`: option guards, the load rule, the workload file and verdicts, with no Docker. The `test:scripts` glob selects it; `package.json` does not change
- [x] 2.3 Add the Glossary section and the Files table rows to `scripts/perf/README.md`, including that this client takes the validate-profile lock
- [x] 2.4 Evidence: run the client on unchanged code under the limits and record the baseline in the design's Evidence section. The expected misses are `detail-repeat`, `detail-spread`, `first-list` and `first-detail`. Also time a detail for a mechanic with no catalog keywords against one with them, to size the 12-card tail (design Decision 10)
- [x] 2.5 Independent implementation review until no material findings remain, recorded in the design. Commit the slice; the orchestrator merges it and narrows the claim

## 3. Slice C: One-Pass Snapshot Read

- [x] 3.1 Replace `OrderedIdsSql` and the id-list batches in `CatalogRulesSupportCards.ReadAsync` with keyset batches by id. Drop legal-nowhere cards with a `CatalogRulesSupportCards.IsLegalAnywhere(facts)` helper that applies the snapshot's per-format rule, so `Completed` still counts the legal cards (design Decision 4)
- [x] 3.2 Add the equivalence test against test-local copies of the old SQL: the same cards, order and facts as the replaced read, over cards legal nowhere, `restricted` only, `banned` everywhere, and with a format omitted. Retarget the four `unnest(@formats)` matches in `RulesSupportRoutePostgreSqlTests.cs` to the keyset batch SQL, keeping each test's intent. The other snapshot and startup-build tests must pass unchanged
- [x] 3.3 Evidence: on `grimoire-validate` under the limits, record three `1510` `elapsedMs` values after restarts, each with `cardCount` 33,383. If their median is above 4,000 ms, stop and report to the owner before slice B. **Stopped 2026-12-03:** the median was 7,349 ms (design, Evidence); slice B waits for the owner's decision
- [x] 3.4 Independent implementation review until no material findings remain, recorded in the design. Commit the slice; the orchestrator merges it and narrows the claim

## 4. Slice B: Keyword Browse Index And Concurrent Detail

- [ ] 4.1 Before the claim, check that `adopt-independent-change-conventions` does not own `CatalogModule.cs` right now. If it does, wait until its slice E has merged and narrowed (design Decision 9)
- [ ] 4.2 Add `CatalogSearchSql.KeywordBrowseIndexSql(today)` from the existing `BaseWhere` and `BrowseOrder` fragments, with keyword text from `jsonb_array_elements_text` (design Decision 1)
- [ ] 4.3 Add `Catalog/Internal/Reading/CatalogKeywordBrowseIndex.cs` and register it in `CatalogModule.cs`. It holds:
  - the index tagged with `RulesSupportImport` and the date of the read that started its build;
  - the single build slot and read loop;
  - the replacement rule;
  - the positions union;
  - the failure classification around the whole read, observation included;
  - the `READ ONLY` transaction, set through its own private raw-command helper (design Decision 1);
  - `WarmAsync` and `StopBuildsAsync`
- [ ] 4.4 Serve `CatalogReadService.KeywordBrowseAsync` from the index:
  - move the summary tail of `SearchPageAsync` into a shared `SummariesAsync`;
  - keep the list routes on the SQL path;
  - keep the internal three-argument constructor, building its own index;
  - update the two `PlaytestSupport` test constructors
- [ ] 4.5 Start the index warm-up from `CatalogSupportManifestWarmup` under `Catalog:RulesSupport:BuildAtStartup`, whatever the manifest's availability, and call the index's `StopBuildsAsync` from `StopAsync` (design Decision 5)
- [ ] 4.6 In `GlossaryReadService.GetAsync`, run coverage and examples concurrently (design Decision 3)
- [ ] 4.7 Add the tests of design Decision 8:
  - index equals SQL, over the varied fixtures;
  - test isolation;
  - a new import, and a new UTC day;
  - one build at a time;
  - cancellation and shutdown;
  - a failed build, and a lost privilege;
  - startup with the switch on and off;
  - both detail failure orders
- [ ] 4.8 Independent implementation review until no material findings remain, recorded in the design. Commit the slice; the orchestrator merges it and narrows the claim

## 5. Slice D: Evidence And Documentation

- [ ] 5.1 After slices A, C and B have merged, merge `main`, redo the setup, and run the glossary perf client under the limits. Record every workload, the `1510` times, and `web` memory in the design's Evidence section and the perf README. A miss stops for the owner
- [ ] 5.2 Update the documentation:
  - `docs/architecture.md`: the format snapshot paragraph (one-pass read) and the Glossary Routes' Catalog edge (the index, concurrent detail);
  - `docs/development/development.md`: the format snapshot startup note and its build time;
  - `docs/operations/operations.md`: the startup build, now covering the index, and its switch; and the glossary's "Slow first read" bullet, including the first detail of each new UTC day
- [ ] 5.3 Independent implementation and evidence review of the whole change until no material findings remain, recorded in the design. Commit the slice
- [ ] 5.4 Report ready to merge, with archive steps. The orchestrator merges and archives on `main`, with spec sync
