Status: drafted 12/24/2026; built on `claude/charming-hermann-72fc76` to prove the diagnosis. Not yet approved by the Repository Owner, claimed, or merged.

Rules:
- One contributor. The branch is based on `main` at `64da266b`. Nothing is pushed or merged without the owner's approval.
- Tests run only on simulators made for this change, deleted afterwards. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate gate-search-by-processor-time --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design
- [ ] 1.3 The owner approves the plan, and with it the move from elapsed time to processor time, which relaxes the archived budget; land it on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim gate-search-by-processor-time`

## 2. Fix

- [x] 2.1 `SearchPerformanceTests.swift`: hold the search's processor time to the gate (Decisions 1 to 3)
- [x] 2.2 `docs/development/ios.md`: "The Search Speed Gate"

## 3. Evidence And Review

- [x] 3.1 30 whole `GrimoireTests` runs in a row pass with three simulators at once
- [x] 3.2 Each test fails when search is made slower on purpose, in SQL and in Swift
- [x] 3.3 A full `pnpm ios:test` passes, and `pnpm check:naming` passes
- [x] 3.4 Independent implementation review until no material findings remain, recorded in the design
- [ ] 3.5 Once the claim is on `main`, `pnpm check:write-set --change gate-search-by-processor-time` passes
- [ ] 3.6 After the owner approves, merge into `main` and archive with spec sync
