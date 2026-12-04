Status: approved 2026-12-03. Plan review closed after four rounds (design, Plan Review Evidence), and the Repository Owner approved the plan the same day. Slices A and C are merged; slice C stopped at its 4,000 ms build-time check, and the owner chose "Slice B, then profile" (design Open Decision 3). Slices B and P are merged: B met its warm detail budgets, and P cut the snapshot build with one runtime setting in the image (design, Evidence and Decision 11). Slice D's final run met every budget, and slice D is reviewed and awaits its merge and the archive (task 6.4).

Rules for every slice:
- **Branches and claims.** Write sets are in design Decision 9; `write-set.json` holds their union in phase `planned`. One contributor builds the slices in the order A, C, B, P, D, each on `change/speed-up-mechanic-glossary/<a|c|b|p|d>` cut from `main`, merging `main` in, never rebasing. The orchestrator widens the claim to each slice's files with `pnpm change:claim` before the slice starts, merges it, and narrows the claim back to nothing.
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
- [x] 3.3 Evidence: on `grimoire-validate` under the limits, record three `1510` `elapsedMs` values after restarts, each with `cardCount` 33,383. If their median is above 4,000 ms, stop and report to the owner before slice B. **Stopped 2026-12-03:** the median was 7,349 ms (design, Evidence). The owner chose "Slice B, then profile" (design Open Decision 3), which added slice P
- [x] 3.4 Independent implementation review until no material findings remain, recorded in the design. Commit the slice; the orchestrator merges it and narrows the claim

## 4. Slice B: Keyword Browse Index And Concurrent Detail

- [x] 4.1 Before the claim, check that `adopt-independent-change-conventions` does not own `CatalogModule.cs` right now. It did, so the index is owned by the singleton `CatalogReadService` instead of a registration, and slice B does not touch `CatalogModule.cs` (design Decision 1)
- [x] 4.2 Add `CatalogSearchSql.KeywordBrowseIndex(today)` from the existing `BaseWhere` and `BrowseOrder` fragments, with keyword text from `jsonb_array_elements_text` (design Decision 1)
- [x] 4.3 Add `Catalog/Internal/Reading/CatalogKeywordBrowseIndex.cs`, owned by `CatalogReadService` (as built; the plan registered it in `CatalogModule.cs`). It holds:
  - the index tagged with `RulesSupportImport` and the date of the read that started its build;
  - the single build slot and read loop;
  - the replacement rule;
  - the positions union;
  - the failure classification around the whole read, observation included;
  - the `READ ONLY` transaction, set through its own private raw-command helper (design Decision 1);
  - `StopBuildsAsync`, with the warm-up in `CatalogReadService.WarmKeywordIndexAsync`
- [x] 4.4 Serve `CatalogReadService.KeywordBrowseAsync` from the index:
  - move the summary tail of `SearchPageAsync` into a shared `SummariesAsync`;
  - keep the list routes on the SQL path;
  - keep the internal three-argument constructor, building its own index;
  - update the two `PlaytestSupport` test constructors (no change needed: the three-argument constructor stayed)
- [x] 4.5 Start the index warm-up from `CatalogSupportManifestWarmup` under `Catalog:RulesSupport:BuildAtStartup`, whatever the manifest's availability, and call the index's `StopBuildsAsync` from `StopAsync` (design Decision 5)
- [x] 4.6 In `GlossaryReadService.GetAsync`, run coverage and examples concurrently (design Decision 3)
- [x] 4.7 Add the tests of design Decision 8:
  - index equals SQL, over the varied fixtures;
  - test isolation;
  - a new import, and a new UTC day;
  - one build at a time;
  - cancellation and shutdown;
  - a failed build, and a lost privilege;
  - startup with the switch on and off;
  - both detail failure orders
- [x] 4.8 Evidence: after `pnpm validate`, redo the setup and run the glossary perf client under the limits, every workload in one run. `detail-repeat` and `detail-spread` must each be at most 150 ms per repetition, with `list` and `search` still passing. `first-list` and `first-detail` are recorded, not gated (design Decision 10), so the client's overall exit of 1 from their miss is expected and recorded. Record the run in the design's Evidence section. A miss stops for the owner
- [x] 4.9 Independent implementation review until no material findings remain, recorded in the design. Commit the slice; the orchestrator merges it and narrows the claim

## 5. Slice P: Snapshot Build Profiling

- [x] 5.0 Profile in process, as scratch work with nothing committed, and record the stage split in the design's Evidence section (2026-12-03)
- [x] 5.1 Profile in the container, as scratch work with nothing committed: on `grimoire-validate` under the limits, trace three startup builds through the runtime's EventPipe variables and time three untraced, then recreate `web` from the committed Compose file. Capture the "before" full-seed digest of task 5.4 on this pre-cut image. Record each part's inclusive share and each `1510` time in the design's Evidence section (design Decision 11) (2026-12-04; the traces ran on the precompiled image, a deviation the Evidence records)
- [x] 5.2 Take the candidates of design Decision 11 in its order: start warm, parse less, allocate less, cache within one build, use both CPUs. The orchestrator claims slice P's files once (Decision 11, Write set). Start warm was enough (2026-12-04)
- [x] 5.3 Implement the candidate. For start warm, first run the tiered-compilation pre-check, then try ReadyToRun on the Dockerfile's publish line and keep it only under Decision 11's cost rule. As done: ReadyToRun gave no gain and was dropped; the pre-check's `DOTNET_TC_CallCountingDelayMs=0` became one `ENV` in the Dockerfile's runtime stage (Decision 11, Outcome). For a code change, add the equivalence test that builds the snapshot with and without it and compares every card's assessment, blocker keys and list membership, and the counts; a cache also gets a test that its key covers everything the cached function reads. The existing snapshot, route and startup-build tests must pass unchanged. Then time three untraced builds on a `grimoire-validate` image rebuilt from the slice branch: at a median of 4,000 ms or less go on to 5.4; otherwise repeat 5.2 and 5.3 with the next candidate, and when none remains, record the best median and stop for the owner. Median 3,943 ms (2026-12-04)
- [x] 5.4 Compare the full-seed snapshot on `grimoire-validate` before (captured in 5.1) and after the cut: every list's count and a SHA-256 digest of every card's assessment and blocker keys in id order, recorded in the design's Evidence section. Any difference is a defect. No difference (2026-12-04)
- [x] 5.5 Evidence: after `pnpm validate`, redo the setup and run the glossary perf client under the limits. `first-list` and `first-detail` must each be at most 5,000 ms in every round, with every warm budget still passing; record the `1510` times, the gated `web` container's `DOTNET_TC_CallCountingDelayMs` from `docker inspect`, and the warm p95s and `web` memory beside slice B's. A miss stops for the owner. Passed: `first-list` 3,559–3,648 ms, `first-detail` 3,587–3,664 ms (2026-12-04)
- [x] 5.6 Independent implementation review until no material findings remain, recorded in the design. Commit the slice; the orchestrator merges it and narrows the claim

## 6. Slice D: Evidence And Documentation

- [x] 6.1 After slices A, C, B and P have merged, merge `main`, redo the setup, and run the glossary perf client under the limits. Record every workload, the `1510` times, and `web` memory in the design's Evidence section and the perf README. A miss stops for the owner. Every budget passed (2026-12-04)
- [x] 6.2 Update the documentation:
  - `docs/architecture.md`: the format snapshot paragraph (one-pass read), the Glossary Routes' Catalog edge (the index, concurrent detail), and one clause in the `Dockerfile` bullet on the runtime image's `DOTNET_TC_CallCountingDelayMs=0`;
  - `docs/development/development.md`: the format snapshot startup note and its build time;
  - `docs/operations/operations.md`: the startup build, now covering the index, and its switch; the image's `DOTNET_TC_CallCountingDelayMs=0` and why, and to rerun the glossary perf client's `first-list` workload after any bump of the `aspnet` runtime image or the SDK, expecting a `1510` build of about 4 s; and the glossary's "Slow first read" bullet, including the first detail of each new UTC day
- [x] 6.3 Independent implementation and evidence review of the whole change until no material findings remain, recorded in the design. Commit the slice
- [ ] 6.4 Report ready to merge, with archive steps. The orchestrator merges and archives on `main`, with spec sync
