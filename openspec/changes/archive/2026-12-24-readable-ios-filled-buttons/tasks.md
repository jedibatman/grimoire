Rules for every group:
- App and test paths are under `src/ios/`. Touch only the files in `write-set.json`.
- Tests run only in simulators, under `GRIMOIRE_UI_TESTING=1` or with in-memory stores. Never `grimoire-app`.
- Commit code, evidence, and ticked tasks together, unsigned.

Review tier: T1 for the whole change (one style and the buttons that use it).

## 1. Plan Approval

- [x] 1.1 `pnpm exec openspec validate readable-ios-filled-buttons --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check` pass
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record
- [x] 1.3 The Repository Owner approves the plan; record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main` and claim it with `pnpm change:claim readable-ios-filled-buttons`

## 2. The Buttons

- [x] 2.1 `GrimoireTests/Components/FilledButtonStyleTests.swift` (design, Decision 2): enabled, pressed, and disabled text in both appearances, and the control on the system's style
- [x] 2.2 `Grimoire/Components/FilledButtonStyle.swift` (design, Decision 1), used by every filled button; both toolbar items hide the shared background
- [x] 2.3 `scripts/ios/filled-buttons.test.mjs` (design, Decision 2)
- [x] 2.4 `docs/design/design-system.md`, iPhone Mapping: the filled button; `docs/development/ios.md`: the script test joins the list
- [x] 2.5 Before and after screenshots in light and dark, with the measured contrast in the Build Record

## 3. Review And Acceptance

- [x] 3.1 Independent review of the implementation and evidence at T1 until no material findings remain, recorded in the Review Record
- [x] 3.2 `pnpm ios:test`, `pnpm test:scripts`, `pnpm check:naming`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate readable-ios-filled-buttons --strict`, and `git diff --check` pass; record each in the Build Record
- [x] 3.3 After the claim, `pnpm validate` and `pnpm check:write-set` pass with the current `main` merged in
- [x] 3.4 With the owner's OK, merge into `main` and archive with spec sync
