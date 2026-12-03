Status: drafted 2026-12-03. Plan review is recorded in the design's Plan Review Evidence. The Repository Owner approves next. No task below has started.

Rules for every slice:
- **Files.** Write sets are in design Decision 9 and `write-set.json` (phase `planned`). Slices A, B and C touch disjoint files and may run in parallel worktrees on `change/speed-up-mechanic-glossary/<a|b|c>`. Slice D runs after all three have merged.
- **Stacks.** Use only `grimoire-validate`, never `grimoire-app`. Measuring runs hold the validate-profile lock, never force it, and start at a 1-minute load under 5.
- **Rules text.** Commit no Comprehensive Rules text. The perf client uses the owner's ingested edition and never reads or prints rule text.
- **Before each slice commit.** Run `pnpm validate`, `pnpm check:naming` and `pnpm check:write-set`. Commit the slice's code, evidence and ticked tasks together, unsigned.

## 1. Plan Approval

- [ ] 1.1 Run `pnpm exec openspec validate speed-up-mechanic-glossary --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming` and `git diff --check`
- [ ] 1.2 Complete independent plan review until no material feedback remains, recorded in the design's Plan Review Evidence
- [ ] 1.3 The Repository Owner approves the plan through the orchestrator. Record the date and the answer to design Open Decision 1
- [ ] 1.4 The orchestrator sets `write-set.json` to `building` and claims it with `pnpm change:claim speed-up-mechanic-glossary` on `main`

## 2. Slice A: Glossary Perf Client And Baseline

- [ ] 2.1 Add `scripts/perf/glossary/perf.mjs`, `workloads.json` and `lib/` (plan and guards, workloads, verdicts) as design Decision 6 describes: the project, origin, output and limit guards; the validate-profile lock; the read-only fixture check; mechanic ids from the list; the house latency shape; and the restart rounds
- [ ] 2.2 Add `scripts/perf/glossary/glossary-perf.test.mjs` (option guards, workload file, verdicts; no Docker) and add it to `test:scripts` in the root `package.json`
- [ ] 2.3 Add the Glossary section and the Files table rows to `scripts/perf/README.md`
- [ ] 2.4 Evidence: run the client on unchanged code under the limits and record the baseline in the design's Evidence section (expected misses: `detail-repeat`, `detail-spread`, `first-list`, `first-detail`)
- [ ] 2.5 Independent implementation review until no material findings remain, recorded in the design. Commit the slice

## 3. Slice B: Keyword Browse Index And Concurrent Detail

- [ ] 3.1 Add `CatalogSearchSql.KeywordBrowseIndexSql(today)` from the existing `BaseWhere` and `BrowseOrder` fragments (design Decision 1)
- [ ] 3.2 Add `Catalog/Internal/Reading/CatalogKeywordBrowseIndex.cs`: the per-(import, date) entry, the single-flight build on the host stopping token, the replacement rule, the positions union, and `WarmAsync`. Register it in `CatalogModule.cs`
- [ ] 3.3 Serve `CatalogReadService.KeywordBrowseAsync` from the index. Move the summary tail of `SearchPageAsync` into a shared `SummariesAsync`. Keep the list routes on the SQL path, and update the two `PlaytestSupport` test constructors
- [ ] 3.4 Start the index warm-up from `CatalogSupportManifestWarmup` under `Catalog:RulesSupport:BuildAtStartup`, whatever the manifest's availability; stop it on `StopAsync` (design Decision 5)
- [ ] 3.5 In `GlossaryReadService.GetAsync`, run coverage and examples concurrently (design Decision 3)
- [ ] 3.6 Tests from design Decision 8: index-equals-SQL over the varied fixtures, a new import, a new UTC day, single flight, cancellation and shutdown, a failed build, a lost privilege, the startup warm-up with the switch on and off, and both detail failure orders
- [ ] 3.7 Independent implementation review until no material findings remain, recorded in the design. Commit the slice

## 4. Slice C: One-Pass Snapshot Read

- [ ] 4.1 Replace `OrderedIdsSql` and the id-list batches in `CatalogRulesSupportCards.ReadAsync` with keyset batches by id. Drop legal-nowhere cards with a `CatalogRulesSupportCards.IsLegalAnywhere(facts)` helper that applies the snapshot's per-format rule (design Decision 4)
- [ ] 4.2 Add the equivalence test: the same cards, order and facts as the replaced read, over cards legal nowhere, `restricted` only, `banned` everywhere, and with a format omitted. The existing snapshot, route and startup-build tests must pass unchanged
- [ ] 4.3 Evidence: on `grimoire-validate` under the limits, record three `1510` `elapsedMs` values after restarts. If they are not near 3.5 s, stop and report to the owner before slice D
- [ ] 4.4 Independent implementation review until no material findings remain, recorded in the design. Commit the slice

## 5. Slice D: Evidence And Documentation

- [ ] 5.1 After slices A, B and C have merged, merge `main` and run the glossary perf client under the limits. Record every workload, the `1510` times, and `web` memory before and after the startup builds in the design's Evidence section and the perf README. A miss stops for the owner
- [ ] 5.2 Update the documentation:
  - `docs/architecture.md`: the format snapshot paragraph (one-pass read) and the Glossary Routes' Catalog edge (the index, concurrent detail);
  - `docs/development/development.md`: the format snapshot startup note and its build time;
  - `docs/operations/operations.md`: the startup build, now covering the index, and its switch
- [ ] 5.3 Independent implementation and evidence review of the whole change until no material findings remain, recorded in the design. Commit the slice
- [ ] 5.4 Report ready to merge, with archive steps. The orchestrator merges and archives on `main`, with spec sync
