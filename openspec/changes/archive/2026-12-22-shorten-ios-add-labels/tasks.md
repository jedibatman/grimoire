Status: approved by the owner 12/17/2026 (plans page version 4); built, reviewed, and merged into `main` 12/22/2026; archived; checked by the owner on their phone 12/23/2026.

Rules for every group:
- Every string, name, and layout is in the design's Decisions, Global Constraints, and Interfaces. A builder who needs one the design does not give, or finds the code differs from Interfaces Consumed, stops and reports it.
- Write the failing test first in every task that names one, and run it to see it fail.
- App paths are under `src/ios/`. Change only the lines these tasks name in the shared files (design, Coordination); do not change card detail's layout or the image viewer.
- Tests run only in the simulator under `GRIMOIRE_UI_TESTING=1` or in disposable stores. Never `grimoire-app`.
- Before each commit: `pnpm ios:test`, `pnpm check:naming`, and `pnpm check:write-set` (for a docs-only commit, `pnpm run check:openspec`, `pnpm run check:docs`, and `pnpm check:naming`). Commit the group's code, evidence, and ticked tasks together, unsigned.
- Groups 2 to 4 are built in order by one contributor on `change/shorten-ios-add-labels/a` (design, Decision 8).

Review tiers: group 2 T1 (views and copy); group 3 T1 (one toolbar item and a UI test); group 4 T0 (mechanical doc wording); group 5 (whole change) T1.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate shorten-ios-add-labels --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks the labels against the owner's decisions, the spec delta against `openspec/specs/ios-application/spec.md` (each MODIFIED requirement equal to the main text apart from the label edits, the toolbar sentence, and the new scenarios), the toolbar plan against `Collection/CollectionView.swift` and `add-ios-collection-portability`'s Decision 12, and the write set against every path these tasks name
- [x] 1.3 The Repository Owner approves the plan; record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim shorten-ios-add-labels`, and cut `change/shorten-ios-add-labels/a` in its own worktree
- [x] 1.5 On `main`, add a short Coordination note to `openspec/changes/add-ios-collection-portability/design.md` (design, Coordination): the Collection toolbar's trailing side stays Filters and Add, each its own button; Import And Export goes in the leading menu, in its own section below the Sort picker, never as a trailing item; and that change shows the leading menu whenever the collection is loaded, empty included, with the Sort picker only when there are copies. Also add a row to that design's Review Record saying the note came from `shorten-ios-add-labels` and the date the owner approved this plan (task 1.3). Run `pnpm exec openspec validate add-ios-collection-portability --strict` and `pnpm run check:openspec`

## 2. Labels

Review tier: T1.

- [x] 2.1 UI tests, failing first (design, Decision 6): in `GrimoireUITests/SearchTests.swift` (`testSearchOpenAddOneAndUndo` and `testTheImageViewerKeepsTheUndoToast`), `GrimoireUITests/CollectionTests.swift` (`addLightningBoltFromSearch`), and `GrimoireUITests/SymbolsAndPrintsTests.swift` (`openChoosePrinting`), find the row button with `label MATCHES "^Add [^ ]+ #[^ ]+$"`, and in `SearchTests` take the row title as the label after `"Add "`; in `SymbolsAndPrintsTests.testAPrintsImageOpensTheViewerAndAddOneStillAdds`, use `row.buttons["Add \(title)"]`. In `GrimoireUITests/QuickAddTests.swift`, `testAddTwoCardsWithReturnAndUndoTheNewest` opens the screen with the button whose `label == "Add"` in `app.navigationBars["Collection"]` and checks that `app.navigationBars["Add Cards"]` exists and the `Card Name` field has keyboard focus (`value(forKey: "hasKeyboardFocus")`); while Add Cards is open no test queries `app.buttons["Add"]`, which would also find the Collection bar's button behind the sheet; a new `testAnOtherPrintsRowAddsThatPrint` types `bolt`, waits for an option, taps Other Prints, reads the first button matching `^Add [^ ]+ #[^ ]+$` and keeps its `{SET} #{number}`, taps it, and finds the Added This Visit row by its Undo button, labeled `Undo {name} {SET} #{number}` (`label BEGINSWITH "Undo "` and `ENDSWITH " {SET} #{number}"`). Keep every test function name. Run `pnpm ios:test` and record the failures in the Build Record
- [x] 2.2 `Grimoire/Search/CardDetailView.swift`, `PrintRowView`: `Button("Add", action: addOne)` with `.accessibilityLabel("Add \(title)")`, and the file's header and `PrintRowView` comments that quote the button say "Add". Nothing else in the file changes
- [x] 2.3 `Grimoire/Collection/QuickAddModel.swift`: `title = "Add Cards"` and a new `addLabel = "Add"` (design, Interfaces Produced); comments that quote the button say "Add". `Grimoire/Collection/QuickAddSheet.swift`: the main action shows `QuickAddModel.addLabel`; each Other Prints row's button shows "Add" with `.accessibilityLabel("Add \(print.base.title)")`; the header comment says the screen is titled Add Cards and its main action is Add. `Grimoire/Collection/CollectionView.swift`, `toolbar`: the add button becomes `Button { showingQuickAdd = true } label: { Label(QuickAddModel.addLabel, systemImage: "plus") }` (design, Decision 5), and the header comment says the Add Cards screen; nothing else in the toolbar changes yet
- [x] 2.4 `pnpm ios:test` passes; the group 2 tests pass and no other test changed result; record the counts in the Build Record

## 3. Collection Toolbar

Review tier: T1.

- [x] 3.1 `GrimoireUITests/CollectionToolbarTests.swift`, new, failing first, under `GRIMOIRE_UI_TESTING=1`: `testFiltersAndAddAreSeparateButtons`. Every lookup is scoped to `app.navigationBars["Collection"]` and matches `label == "Add"` or `label == "Filters"`. On the empty collection, the Collection bar has a button labeled "Add" and none labeled "Filters" or "Quick Add". Tap Add, type `bolt`, press Return, wait for "Owned: 1" on the option, and tap `app.navigationBars["Add Cards"].buttons["Done"]`. Then wait until Filters and Add are both hittable in the Collection bar and each one's frame reads the same twice, 0.3 seconds apart (at most 10 seconds), so the bar has settled. Attach both frames and the gap `add.frame.minX - filters.frame.maxX` with `XCTAttachment` (lifetime `.keepAlways`) before any assertion, since `continueAfterFailure` is false. Then assert that the frames do not intersect, Add's `minX` is greater than Filters' `maxX`, and the gap is at least `minimumGap`. With the toolbar as group 2 left it (the plus icon, no spacer), run it and record the merged gap G0 in the Build Record
- [x] 3.2 `Grimoire/Collection/CollectionView.swift`, `toolbar`, per the design's Collection Toolbar Layout: `ToolbarSpacer(.fixed, placement: .topBarTrailing)` sits between Filters and Add only when both show. The Sort menu, Filters, and Add do not otherwise change
- [x] 3.3 Run the test again and record the separated gap G1; set `minimumGap` to `(G0 + G1) / 2` rounded down to a whole point, with G0 and G1 in a comment; the test passes with the spacer and fails with it removed (record both runs). If G1 − G0 is under 4 points, stop and report (design, Decision 6)
- [x] 3.4 `pnpm ios:test` passes; record the counts in the Build Record

## 4. Documents

Review tier: T0.

- [x] 4.1 `README.md`, iPhone row: "a print row's Add and Add To Collection with an exact Undo, and an Add Cards screen (the web's Quick Add)" in place of "Add One and Add To Collection with an exact Undo, and Quick Add". The web rows do not change
- [x] 4.2 `docs/architecture.md`, iPhone App: the Collection tab holds "the Add Cards screen" in place of "Quick Add"
- [x] 4.3 `docs/development/ios.md`: "the collection with its Add Cards screen" in place of "the collection with Quick Add", and `SymbolsAndPrintsTests.swift` and `CollectionToolbarTests.swift` added to the list of UI test files that launch with `GRIMOIRE_UI_TESTING=1`
- [x] 4.4 `pnpm run check:docs`, `pnpm run check:openspec`, `pnpm check:naming`

## 5. Whole-Change Review And Acceptance (Orchestrator)

Review tier: T1.

- [x] 5.1 Whole-branch review at T1 by a fresh reviewer, including `openspec-verify-change` and a check that `improve-ios-card-detail` task 4.3 changes the `canAdd` comment in `src/ios/Grimoire/Search/CardDetailModel.swift` to "Add" (that change's file; design, Coordination); fix and rereview until no material findings remain; record it in the Review Record
- [x] 5.2 Acceptance: `pnpm ios:test`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate shorten-ios-add-labels --strict`, and `git diff --check` pass; record each in the Build Record
- [x] 5.3 Merge into `main` (merging by hand any shared file a sibling changed first, per the design's Coordination) and archive with spec sync
- [x] 5.4 Ask the owner to install from a `main` build and check the row and screen labels, the Add Cards title, and that Filters and Add look like two buttons; record the result **Result:** The owner checked the installed `main` build on 12/23/2026: "undo works, all the changes are there it seems", with no single item called out.
