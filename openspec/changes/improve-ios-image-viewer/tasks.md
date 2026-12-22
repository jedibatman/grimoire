Status: approved by the owner 12/17/2026 (plans page version 4); building since 12/22/2026.

Rules for every group:
- Every path, name, value, string, and signature is in the design's Global Constraints and Interfaces. A builder who needs one the design does not give, or finds the code differs from Interfaces Consumed, stops and reports it.
- Write the failing test first in every task that names one, and run it to see it fail.
- App paths are under `src/ios/`. No new dependency; no test touches the network (UI tests run under `GRIMOIRE_UI_TESTING=1`, offline).
- Do not change card detail's layout, `ViewedImage`, `CardImageView`, or any add label; edit `CardDetailView.swift`, `ChoosePrintingSheet.swift`, and `GroupDetailView.swift` only where the design's Openers says.
- Before each commit: `pnpm ios:test`, `pnpm check:naming`, and `pnpm check:write-set`. Commit the group's code, evidence, and ticked tasks together, unsigned.
- One contributor builds groups 2 to 4 in order on `change/improve-ios-image-viewer/a` (design, Decision 7). Each group has an independent review at its tier before the next starts.

Review tiers: group 2 T1 (a pure value type); group 3 T2 (a modal presentation used by three screens, hit testing, accessibility, and the undo guarantee); group 4 T0 (documents); group 5 (whole change) T2.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate improve-ios-image-viewer --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks the decisions against the owner's words, the spec delta against `openspec/specs/ios-application/spec.md` and the sibling changes' deltas (no requirement modified, no name collision), the presentation against the three openers and `SearchTests.testTheImageViewerKeepsTheUndoToast`, the zoom formulas, and the write set against every path these tasks name
- [x] 1.3 The Repository Owner approves the plan; record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim improve-ios-image-viewer`, and cut `change/improve-ios-image-viewer/a` in its own worktree

## 2. Zoom Geometry

Review tier: T1. Produces `ImageZoom`.

- [x] 2.1 `GrimoireTests/Search/ImageZoomTests.swift` (Swift Testing), failing first, for a 300 × 420 frame: `startsUnzoomedWithNoAccessibilityValue` (scale 1, offset zero, `isZoomed` false, value nil); `magnifyingClampsBetweenOneAndFour` (by 0.5 gives scale 1, by 10 gives 4); `magnifyingAroundTheCenterKeepsNoOffset` (by 2 around (150, 210) gives offset zero); `magnifyingAroundAPointKeepsThatPointStill` (by 2 around (75, 105) gives offset (75, 105)); `zoomingOutPullsTheOffsetBackInside` (from scale 4, offset (450, 630), by 0.5 around (150, 210) gives scale 2, offset (150, 210)); `panningIsClampedToTheZoomedImagesEdges` (at scale 2, by (500, −500) gives (150, −210)); `panningUnzoomedDoesNothing`; `doubleTapZoomsTo250PercentAroundTheTapAndBack` (at (75, 105) gives scale 2.5, offset (112.5, 157.5); toggled again gives `ImageZoom()`); `aNearlyUnzoomedPinchSettlesToNone` (1.005 settles to `ImageZoom()`, 1.5 is unchanged); `theAccessibilityValueNamesTheZoom` (2.5 gives "Zoomed to 250%", 1.333 gives "Zoomed to 133%")
- [x] 2.2 `Grimoire/Search/ImageZoom.swift` per the design's Zoom Values and Interfaces Produced; the tests pass
- [x] 2.3 Evidence: `pnpm ios:test` passes; record the counts in the Build Record

## 3. Viewer, Openers, And UI Tests

Review tier: T2. Consumes group 2. Produces `ImageViewer(viewed:onClose:)` and `View.imageViewer(item:)`.

- [x] 3.1 `GrimoireUITests/ImageViewerTests.swift`, failing first against today's viewer, launching under `GRIMOIRE_UI_TESTING=1`, with a private `tapBackdrop(_:below:)` that takes the `enlarged image` element's frame as recorded when the viewer opened, before any zoom (a zoomed frame may be reported scaled), asserts more than 88 points between its bottom and the app's, and taps the app at that frame's horizontal middle, halfway between the two; every test records that frame as soon as the viewer appears; a private `openCardImage(_:)` that searches Lightning Bolt, opens it, and taps the element with identifier `card image`; and a private `zoomValue(_:)` that reads the `enlarged image` element's value as a string, treating a missing value as empty. Every test that closes the viewer waits for the Close Enlarged Image button to go before checking the screen underneath. Tests: `testTheBackdropClosesTheViewer` (the Close Enlarged Image button and the `enlarged image` element appear, and the element's label contains "Lightning Bolt"; the backdrop tap closes it, then card detail's `card image` is still there); `testTapsOnTheImageKeepTheViewerOpen` (a single tap at the center of `enlarged image` and one at its own edge area, `coordinate(withNormalizedOffset: CGVector(dx: 0.05, dy: 0.95))`, each leave the Close button present after 1 second); `testPinchZoomsAndTheBackdropStillCloses` (`pinch(withScale: 3, velocity: 1)` on `enlarged image` makes its value start with "Zoomed to "; the backdrop tap then closes the viewer); `testDoubleTapZoomsInAndOut` (a double tap makes the value "Zoomed to 250%", a second makes it empty or missing); `testTheCloseButtonCloses` (the button's frame is at least 44 points square and lies above the image's frame); `testTheEscapeKeyCloses` (`app.typeKey(".", modifierFlags: .command)`, which iOS delivers as Escape, closes the viewer; a UI test's own Escape never reaches the app, Build Record); `testGroupDetailsImageOpensTheViewer` (open Lightning Bolt, Add To Collection, Save, go to the Collection tab, open the Lightning Bolt group, tap `card image`, see `enlarged image` with a label containing "Lightning Bolt", tap the backdrop, wait for the Close button to go, and Edit Group is still there)
- [x] 3.2 `Grimoire/Search/ImageViewer.swift`: replace the navigation stack with the design's viewer (Decisions 1 to 5, Global Constraints, Interfaces Produced), including `imageViewer(item:)`; update the file's header comment to name this change
- [x] 3.3 Openers per the design's Openers: `Grimoire/Search/CardDetailView.swift`, `Grimoire/Collection/ChoosePrintingSheet.swift`, and `Grimoire/Collection/GroupDetailView.swift`; `grep -rn "fullScreenCover" src/ios/Grimoire` finds nothing outside `ImageViewer.swift`, and `ImageViewer(url:` is gone
- [x] 3.4 `GrimoireUITests/SearchTests.swift`: in `testTheImageViewerKeepsTheUndoToast`, replace the `navigationBars["Lightning Bolt"].buttons["Done"]` steps with waiting for the Close Enlarged Image button, tapping the backdrop through a private `tapBackdrop(_:below:)` like task 3.1's, with the image's frame recorded when the viewer appears, and waiting for the button to go before the Undo assertion, which is unchanged
- [x] 3.5 `GrimoireUITests/SymbolsAndPrintsTests.swift`: in `testAPrintsImageOpensTheViewerAndAddOneStillAdds`, the viewer is found as the `enlarged image` element whose label contains `Lightning Bolt, {title}` and closed with the Close Enlarged Image button; in the Choose Printing check, it is found the same way and closed with a private `tapBackdrop(_:below:)` like task 3.1's; after the Close button has gone, the sheet still exists. No other line changes. If `improve-ios-card-detail` has landed on `main` first, also switch `GrimoireUITests/CardDetailTests.swift`'s `testARowsOwnControlsDoNotShowIt` from the viewer's Done button to the Close Enlarged Image button, changing no other line (design, Coordination)
- [ ] 3.6 Evidence: `pnpm ios:test` passes; record in the Build Record the counts, three runs of `ImageViewerTests` (Risks: pinch), which presentation path shipped (the clear cover, or the fallback presenter because the transaction did not suppress the slide; design, Decision 1), simulator screenshots of the viewer in light and dark mode, unzoomed and zoomed, over Choose Printing, and at the largest accessibility text size (`UICTContentSizeCategoryAccessibilityXXXL`), which also confirms the Close glyph keeps its fixed size and no caption with the card's name is drawn in any screenshot, and a manual VoiceOver-order check with Accessibility Inspector on the simulator: the image first, read by its title with its zoom value, then the Close Enlarged Image button, the backdrop absent, and the escape action closing the viewer; if `testTheEscapeKeyCloses` cannot reach the app on the simulator, record that and check Escape by hand with a hardware keyboard (design, Risks)

## 4. Documents

Review tier: T0.

- [ ] 4.1 `docs/design/design-system.md`, iPhone Mapping: add an **Enlarged image** bullet after Toasts: the phone's one modal image, the card alone centered over `backdrop` with no panel or drawn title (unlike the web's image dialog), a small Close button in the top corner; closing on a tap anywhere outside the card, the Close Enlarged Image button, VoiceOver's escape, or Escape; pinch, drag, and double-tap zoom clipped to the card's frame; fades in and out; zoom jumps under Reduce Motion; `ImageViewer` and `imageViewer(item:)` in `src/ios/Grimoire/Search/`
- [ ] 4.2 `docs/development/ios.md`, The UI Test Switch: the list of UI test files that launch with the switch names `SymbolsAndPrintsTests.swift` and `ImageViewerTests.swift` too
- [ ] 4.3 `pnpm run check:docs` and `pnpm check:naming` pass

## 5. Whole-Change Review And Acceptance (Orchestrator)

Review tier: T2.

- [ ] 5.1 Whole-branch review at T2 by a fresh reviewer, including `openspec-verify-change`; fix and rereview until no material findings remain; record it in the Review Record
- [ ] 5.2 Acceptance: `pnpm ios:test`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate improve-ios-image-viewer --strict`, and `git diff --check` pass; record each in the Build Record
- [ ] 5.3 Merge into `main`, archive with spec sync, and ask the owner to install from a `main` build and check on the phone: the shade, pinch and double-tap zoom, closing by tapping anywhere outside the card (zoomed and not), that a tap on the card does not close it, that the Close button is easy to hit, and that a pinch doesn't drift (the image does not slide while pinching); record the result
