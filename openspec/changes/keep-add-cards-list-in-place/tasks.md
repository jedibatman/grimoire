Rules for every group:
- App and test paths are under `src/ios/`. Touch only the files in `write-set.json`.
- Tests run only in simulators, under `GRIMOIRE_UI_TESTING=1` or with in-memory stores. Never `grimoire-app`.
- "Keyboard hidden" means a simulator with `AutomaticMinimizationEnabled` set to YES in `com.apple.keyboard.preferences` and `com.apple.Preferences`, then restarted; "keyboard shown" means a new simulator without it.
- Commit code, evidence, and ticked tasks together, unsigned.

Review tier: T1 for the whole change (one view and its tests).

## 1. Plan Approval

- [x] 1.1 `pnpm exec openspec validate keep-add-cards-list-in-place --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check` pass
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record
- [x] 1.3 The Repository Owner approves the plan; record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main`, claim it with `pnpm change:claim keep-add-cards-list-in-place`, and cut `change/keep-add-cards-list-in-place/a`

## 2. The Fix

- [x] 2.1 `GrimoireTests/Collection/AddCardsScrollTests.swift`, new, failing first (design, Decision 2): on today's code the Add Cards test fails and the control passes; record both
- [x] 2.2 `GrimoireUITests/QuickAddTests.swift` (design, Decision 3): the Undo test without its workaround; on today's code, record that it fails with the keyboard hidden and passes with it shown
- [x] 2.3 `Grimoire/Collection/QuickAddSheet.swift` (design, Decision 1): the Card Name field stops observing the keyboard notification when it begins editing and when the list scrolls; the header comment names this change
- [x] 2.4 `AddCardsScrollTests` and `QuickAddTests` pass with the keyboard hidden and shown, 4 runs each. On the built code, a temporary UI test with a temporary hook in the app that posts the notification (neither committed) checks, hidden and shown, that Return with the field scrolled away shows it again, that 6 of 6 upward drags starting on the field scroll the list, and that the list stays put on the notification after the Set picker and an Other Prints Add. It also records where the list goes, on today's code and with the fix, after tapping an option row with the field scrolled away and after a refused foil Add in Other Prints; before each of these two taps it taps plain row text and scrolls back down, so that today's jump is already used up, and the list must then go where it does today or stay put. Record the results. If any check fails, stop and return the plan to review

## 3. Review And Acceptance

- [ ] 3.1 Independent review of the implementation and evidence at T1 until no material findings remain, recorded in the Review Record
- [ ] 3.2 `pnpm ios:test`, `pnpm validate`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate keep-add-cards-list-in-place --strict`, and `git diff --check` pass; record each in the Build Record
- [ ] 3.3 With the owner's OK, merge into `main` and archive with spec sync
