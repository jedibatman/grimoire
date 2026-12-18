Status: drafted 2026-12-04; plan review closed (design, Plan Review Evidence); approved by the Repository Owner 2026-12-04. Next: the claim, after `track-and-shorten-validation` archives (task 1.4).

Rules:
- One contributor builds the change on `change/clone-migrated-test-databases/1`, cut from `main` after the orchestrator claims `write-set.json`.
- Tests run only in disposable stacks: the integration tests' own containers and `grimoire-validate` through `pnpm validate`. Never `grimoire-app`. Change no production code, test body beyond the setup call, or assertion. Nothing is pushed.
- Measuring runs hold the validate-profile lock and start at a 1-minute load under 3, with a 4-minute cap after which the run starts anyway and its load is recorded.
- Before the commit: `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate clone-migrated-test-databases --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design
- [x] 1.3 The Repository Owner approves the plan through the orchestrator; record the date and any choice. Approved 2026-12-04 through the orchestrator (owner's words: "Approve it"); no further choices
- [ ] 1.4 After `track-and-shorten-validation` and `skip-unaffected-ci-jobs` archive, rebase the delta on the synced "Compact Validation Gate" if it differs (`skip-unaffected-ci-jobs` changes its CI sentence, which this delta still carries in its old form), then the orchestrator sets `write-set.json` to `building` and claims it with `pnpm change:claim clone-migrated-test-databases` (design Decision 7)

## 2. Build

- [ ] 2.1 `PostgreSqlFixture`: add `ResetToMigratedAsync` (design Decision 2), make `ResetAsync` drop the template first (Decision 3), switch `ResetWithCatalogDataAsync` to the clone, and give `DumpAsync` a schema-only option
- [ ] 2.2 Add `Persistence/TemplateClonePostgreSqlTests.cs` with the three tests of design Decision 5
- [ ] 2.3 Switch the 17 other setup paths of design Decision 4, one call each
- [ ] 2.4 Add a short paragraph on how integration tests get their database (the template, the clone, which tests keep the real `migrate`) to `docs/development/development.md`

## 3. Evidence And Review

- [ ] 3.1 Base: three quiet-machine gates on the build branch's merge base, from the run history where it has them (design Decision 6)
- [ ] 3.2 After: three quiet-machine gates on the branch, with the base's totals plus the new proof tests, zero failures, and no new skips. Record the medians of the `dotnet` lane and the integration assembly against the base, the collection-seconds sum, the real `migrate` calls left, and template rebuilds per collection. If the median gain is under 30 seconds, report to the owner before merging
- [ ] 3.3 Independent implementation review until no material findings remain, recorded in the design. Commit, and ask the orchestrator to merge
- [ ] 3.4 After the merge, the next CI run the owner approves is green with the shard check passing; record each integration shard's duration against the last green run before it. Then, before archiving, check the delta's "Compact Validation Gate" against the synced text once more and rebase it if it differs, so the archive does not restore an older CI sentence; then archive with spec sync
