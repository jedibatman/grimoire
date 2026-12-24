Status: drafted 12/24/2026; the fixes are built on `claude/elated-shannon-e91870` to prove the diagnosis. The Repository Owner approved the plan and the merge into local `main` 12/24/2026; uploading `main` to GitHub is not approved.

Rules:
- One contributor. The branch is based on `main` at `c5ecc435`. Nothing is pushed or merged without the owner's approval.
- UI and unit tests run only on simulators made for this change. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-ios-test-flakes --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design
- [x] 1.3 The owner approves the plan; land it on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim fix-ios-test-flakes`

## 2. Fix

- [x] 2.1 `CardDetailTests.swift`: aim the rows (Decision 1)
- [x] 2.2 `AppModelTests.swift`: `waitUntil` counts looks, and the file's three other 5 second waits use it (Decision 2)
- [x] 2.3 `QuickAddTests.swift`: drag above the keyboard, and tap a print other than the option's (Decision 3)
- [x] 2.4 `AddCardsScrollTests.swift`: keep the on-screen keyboard down (Decision 4)
- [x] 2.5 `docs/development/ios.md`: "Tests On A Busy Simulator"

## 3. Evidence And Review

- [x] 3.1 Each named test passes 30 runs in a row, and fails with the behavior it guards broken; record both in the design
- [x] 3.2 Two full `pnpm ios:test` runs pass, and `pnpm check:naming` passes
- [x] 3.3 Independent implementation review until no material findings remain, recorded in the design
- [x] 3.4 Once the claim is on `main`, `pnpm check:write-set --change fix-ios-test-flakes` passes
- [x] 3.5 After the owner approves, merge into `main` and archive with spec sync
