## Context

`add-ios-catalog-and-collection` (archived 12/16/2026) gave the phone the web's add labels: "Add One" on each card detail print row and as the Quick Add screen's main action and Other Prints buttons, and a "Quick Add" text button in the Collection toolbar that opens a screen titled "Quick Add" (its App Strings table, now history). The owner's phone check on 12/17/2026 asked for shorter labels and for the Collection toolbar's Filters and Quick Add buttons to stop looking like one button. The owner's decisions page (12/17/2026) settled the labels and gave this change the add buttons; three sibling changes take card detail, the image viewer, and the look and feel.

What exists today:

- **Card detail.** `Search/CardDetailView.swift`, `PrintRowView`: `Button("Add One", action: addOne)`, bordered, large, with `.accessibilityLabel("Add One \(title)")`, where `title` is `CardDetailModel.printTitle(print.base)`, `{SET} #{number}`. The same screen has a filled "Add To Collection" button near the top (`CardDetailView.addToCollection`) and the same label in each row's context menu.
- **Quick Add.** `Collection/QuickAddModel.swift` holds `static let title = "Quick Add"`, used as the toolbar button's text (`CollectionView.swift`) and the sheet's inline navigation title (`QuickAddSheet.swift`). The sheet's main action is `Text("Add One")` (bordered prominent, accent); each Other Prints row has `Button("Add One")` with `.accessibilityLabel("Add One \(print.base.title)")`.
- **Collection toolbar.** `Collection/CollectionView.swift`, `toolbar`: when the collection is loaded and not empty, a Sort `Menu` at `.topBarLeading` and an icon-only Filters button (`Label(CollectionFilterSheet.title, systemImage: "line.3.horizontal.decrease.circle")`, `.fill` while filters are on) at `.topBarTrailing`; when the collection and the catalog are open (`canQuickAdd`), a `Button(QuickAddModel.title)` also at `.topBarTrailing`. On iOS 26 and later, adjacent bar items in one placement share one Liquid Glass background, so Filters and Quick Add draw as one capsule. The iOS 27.2 SDK has `ToolbarSpacer(_ sizing: SpacerSizing = .flexible, placement:)` and `sharedBackgroundVisibility(_:)` (both iOS 26 and later) to split or remove that shared background.
- **Internal names.** `AddOneModel` (toast key `add-one`), `QuickAddModel`, `QuickAddSheet`, the stored settings keys `quickAdd.finish`, `quickAdd.condition`, and `quickAdd.set`, the event tokens `quick_add` (`catalog_search` `surface`, `card_viewed` `source`, `copy_added` `source`, `undo` `source`), and the spec headings "Phone Owned Counts And Add One" and "Phone Quick Add", which six files cite in comments.
- **UI tests** find the row button with `label BEGINSWITH "Add One "` (`SearchTests.swift` twice, `CollectionTests.swift`, `SymbolsAndPrintsTests.swift`) or `row.buttons["Add One \(title)"]` (`SymbolsAndPrintsTests.swift`), and the toolbar button with `app.navigationBars.buttons["Quick Add"]` (`QuickAddTests.swift`). "Add " alone would also match "Add To Collection", so the new lookups use a pattern.
- **Docs.** `README.md`'s iPhone row says "Add One and Add To Collection with an exact Undo, and Quick Add"; `docs/architecture.md`'s iPhone App section says the Collection tab has "Quick Add"; `docs/development/ios.md` says "the collection with Quick Add" and lists the UI test files that use the UI testing switch. `scripts/naming/terms.json` holds banned legacy terms only, none of these strings, so it does not change.
- **The web** (`vue-frontend-application`, `docs/design/design-system.md`'s web rules) keeps "Add One" and "Quick Add" and is not touched.

## Goals / Non-Goals

**Goals:** the owner's labels on the phone; Filters and Add drawn as two buttons; tests that hold both; docs that name the phone's screen as it now reads.

**Non-Goals:** card detail's layout, row tap, legality, and Oracle text container (`improve-ios-card-detail`); the image viewer (`improve-ios-image-viewer`); fonts and rarity colors (the look-and-feel change); the web's labels; renaming types, files, keys, or events; the Import And Export menu item (`add-ios-collection-portability`).

## Decisions

### Decision 1: The labels (owner, 12/17/2026)

| Where | Today | After |
| --- | --- | --- |
| Card detail print row button | "Add One", read "Add One {SET} #{number}" | "Add", read "Add {SET} #{number}" |
| Collection toolbar | "Quick Add" text | `plus` icon, read "Add" |
| The screen it opens, title | "Quick Add" | "Add Cards" |
| That screen's main action | "Add One" | "Add" |
| That screen's Other Prints row button | "Add One", read "Add One {SET} #{number}" | "Add", read "Add {SET} #{number}" |

"Add To Collection", "Add One More", "Other Prints", "Full Form", "Added This Visit", and every toast and status sentence stay as they are. None of the toasts says "Add One" or "Quick Add" today ("Added 1 {name} ({SET} #{number}). You now own {n}."), so none changes.

### Decision 2: Internal names stay

Types (`AddOneModel`, `QuickAddModel`, `QuickAddSheet`), files, `AddOneModel.toastKey = "add-one"`, the `quickAdd.*` settings keys, the `quick_add` event tokens, and test function names keep their names:

- **Settings keys** hold the owner's Finish, Condition, and Set choices on the phone; a new key would drop them.
- **Event tokens** are the usage event contract that `pnpm ios:events-report` and the recognition lab read; `quick_add` names the surface, matches the web's term, and is not shown to the reader. Changing it would be a contract change with no reader benefit.
- **The toast key** `add-one` is an identifier no one sees; card detail dismisses it on leaving, and `ToastCenterTests` use it as their example key.
- **Test function names** sit in files the sibling changes also edit (`SearchTests.swift`, `SymbolsAndPrintsTests.swift`); renaming them would turn each label edit into a merge conflict.

Comments in the files this change edits that quote the on-screen label are updated; comments that name the feature ("Add One", "Quick Add") as its internal name stay.

### Decision 3: Requirement headings stay

OpenSpec 1.4.1 supports `RENAMED` requirements, but the headings "Phone Owned Counts And Add One" and "Phone Quick Add" are identifiers cited in comments across six files, and "Phone Quick Add" mirrors the web's "Quick Add Page" that its text names. The requirements' text carries the new labels; the headings keep naming the behavior. A later rename can ride a change that touches those comments anyway.

### Decision 4: A fixed toolbar spacer separates Filters and Add

The trailing toolbar becomes `[Filters]`, `ToolbarSpacer(.fixed, placement: .topBarTrailing)`, `[Add]`, so iOS draws two glass buttons with a gap, each its own capsule, in the places they hold today. The spacer is emitted only when both Filters and Add show (the collection loaded and not empty, and `canQuickAdd`); with one of them, nothing changes. Add stays rightmost.

Rejected:

- **`sharedBackgroundVisibility(.hidden)` on one item.** That button loses its glass and looks unlike every other bar button in the app.
- **Moving Filters to `.topBarLeading` beside Sort.** It groups the two view controls, but it moves a button the owner already reaches for, and Sort and Filters would then merge on the left.
- **A prominent tinted Add (`.buttonStyle(.glassProminent)`).** "Collection And Search Tabs" allows one filled action per screen, and the empty Collection already has its filled "Search Cards".
- **Making Add a `Menu` with a primary action.** It hides its other items behind a long press.

### Decision 5: The plus button

`Button { showingQuickAdd = true } label: { Label(QuickAddModel.addLabel, systemImage: "plus") }`. In a toolbar a `Label` shows only its icon, VoiceOver reads its title, and at accessibility text sizes a long press shows "Add" in the Large Content Viewer, as SwiftUI does for every bar button. No tint or style is added. Filters keeps its icons.

### Decision 6: Tests find buttons by pattern, and the toolbar test measures the gap

- **Row button lookups** use `label MATCHES "^Add [^ ]+ #[^ ]+$"`, which matches "Add M10 #146" and not "Add To Collection", "Add", or "Add One More". `SearchTests` reads the row title as the label without its first four characters (`"Add "`). `SymbolsAndPrintsTests` uses `row.buttons["Add \(title)"]`.
- **`QuickAddTests`** opens the screen with `app.navigationBars.buttons["Add"]` and checks the `Add Cards` navigation bar; a new test adds a print from Other Prints by its `Add {SET} #{number}` button.
- **`CollectionToolbarTests`** (new, owned): on an empty collection the Collection bar shows Add and no Filters; after one add through the Add Cards screen, Filters and Add are both hittable, their frames do not intersect, and the horizontal gap from Filters' `maxX` to Add's `minX` is at least `minimumGap`. XCUITest cannot see a glass background, so the gap is the proxy. The builder writes the test before the spacer, runs it, and records the merged gap G0; adds the spacer and records the separated gap G1; and sets `minimumGap` to the midpoint `(G0 + G1) / 2`, rounded down to a whole point, with both figures in a comment and in the Build Record. If G1 − G0 is under 4 points, the proxy cannot tell the two apart: the builder stops and reports instead of weakening the test.

### Decision 7: No events, no migration, no web change

No new usage event, no event payload change, no `user.sqlite` change, no catalog change. The web's labels and the `vue-frontend-application` spec are untouched.

### Decision 8: Build on one branch, after approval

The change lands on `main` in phase `planned`, is claimed with `pnpm change:claim shorten-ios-add-labels` after the owner approves, and is built on `change/shorten-ios-add-labels/a` in its own worktree, groups in order. It does not wait on its siblings or on `add-ios-collection-portability`; see Coordination for the shared files.

## Global Constraints

### App Strings

Only the strings this change alters or adds. Everything else stays as the archived `add-ios-catalog-and-collection` App Strings table and later changes left it.

| Where | String |
| --- | --- |
| Card detail print row button | "Add" (accessible name "Add {SET} #{number}") |
| Collection toolbar add button | `plus` icon; accessible name "Add" (`QuickAddModel.addLabel`) |
| Add Cards screen title | "Add Cards" (`QuickAddModel.title`) |
| Add Cards screen main action | "Add" (`QuickAddModel.addLabel`) |
| Add Cards screen Other Prints row button | "Add" (accessible name "Add {SET} #{number}") |

### Collection Toolbar Layout

| Placement | Item | Shows when |
| --- | --- | --- |
| `.topBarLeading` | Sort menu (unchanged) | collection loaded and not empty |
| `.topBarTrailing` | Filters (unchanged) | collection loaded and not empty |
| `.topBarTrailing` | `ToolbarSpacer(.fixed)` | Filters and Add both show |
| `.topBarTrailing` | Add (`plus`) | `canQuickAdd` (collection and catalog open) |

## Interfaces Consumed

- `CollectionView.toolbar`, `canQuickAdd`, `showingQuickAdd`, `model.phase`, `model.isEmpty`, `CollectionFilterSheet.title` ("Filters").
- `PrintRowView` in `CardDetailView.swift`: `title`, `addOne: (() -> Void)?`.
- `QuickAddSheet.actionButtons`, `QuickAddSheet.otherPrints(_:)`, `print.base.title` (`{SET} #{number}`).
- SwiftUI `ToolbarSpacer(_:placement:)` with `SpacerSizing.fixed` (iOS 26 and later; the app targets iOS 27).

## Interfaces Produced

```swift
extension QuickAddModel {
    static let title = "Add Cards"   // was "Quick Add"
    static let addLabel = "Add"      // new: the toolbar button's accessible name and the screen's main action
}
```

No other signature changes. `CardDetailView` and the Other Prints rows keep their labels as literals, as today.

## Coordination

- **`improve-ios-card-detail`** shares `Search/CardDetailView.swift`, `SearchTests.swift`, `SymbolsAndPrintsTests.swift`, `CollectionTests.swift`, `CardDetailTests.swift` (new in that change; it finds a print row's add button, which this change renames from `Add One {title}` to `Add {title}`, so whichever change merges second updates that lookup), and the three docs. This change edits only the row button's title and accessible name in `CardDetailView.swift`; whichever change merges second keeps the other's edit. Its requirements and tests name the row's button "Add" and find it by the Decision 6 pattern. This change keeps "Print Images In Print Lists" as it is apart from the label: tapping a row's thumbnail opens the enlarged viewer, and a row's Add adds one copy. If the card detail change's "Show That Print" tap needs a different rule for the thumbnail, it says so in its design and this change's MODIFIED copy of that requirement takes the wording before either is claimed, because only one change may modify it.
- **`improve-ios-image-viewer`** shares `SearchTests.swift` (`testTheImageViewerKeepsTheUndoToast`: this change edits its row button lookup, the viewer change its viewer and Done lookups) and `SymbolsAndPrintsTests.swift` (`testAPrintsImageOpensTheViewerAndAddOneStillAdds`, the same split). Whichever merges second keeps both edits in each test. "Print Images In Print Lists" says the thumbnail opens "the enlarged viewer" and nothing about how it looks, so a modal with a shaded backdrop, pinch to zoom, and tap outside to dismiss fits it; this change has read that requirement for the viewer and finds no conflict.
- **`improve-ios-card-detail` also owns `Search/CardDetailModel.swift`**, whose `canAdd` comment says the screen "offers Add One and Add To Collection". This change does not edit that file; the card detail change updates the comment to "Add" (its task 4.3), and whole-change review (task 5.1) checks that it owns the edit. This change does not wait for it (Decision 8).
- **The look-and-feel change** may restyle buttons; it does not change these labels or the toolbar grouping.
- **`add-ios-collection-portability`** shares `Collection/CollectionView.swift` and adds an "Import And Export" item to "the Collection toolbar's menu" (its design, Decision 12; tasks 10.3 and 10.4). After this change, the trailing side is `[Filters]` and `[Add]`, each in its own capsule, and the only menu is the leading Sort menu. The item goes in that leading menu, in its own section below the Sort picker, and never as a new trailing item, which would either join Add's capsule or need another spacer and crowd the large title. The leading menu hides on an empty collection today (`CollectionView.swift`, the `model.phase == .ready, !model.isEmpty` condition), and portability's entry point must work there, so that change shows the leading menu whenever the collection is loaded, with the Sort picker only when there are copies. Because portability's builder reads only its own folder, task 1.5 has the orchestrator add these three points (trailing side stays Filters and Add; Import And Export goes in the leading menu; that menu shows on a loaded empty collection) as a Coordination note in `openspec/changes/add-ios-collection-portability/design.md`. Task 1.5 runs on `main` before the claim, so the file is not in this change's write set. `CollectionToolbarTests` checks only Filters and Add, so it keeps passing after portability lands. If both changes are building at once, whichever merges second merges `toolbar` by hand to the layout above plus the leading item.
- **Spec ownership.** This change modifies every `ios-application` requirement whose text contains "Add One" or "Quick Add": "Phone Owned Counts And Add One", "Phone Quick Add", "Phone Exact Add Undo", "Collection And Search Tabs", "Collection Usage Events", and "Print Images In Print Lists". No active change's delta touches them today. "Phone Copy Add Path" says "quick add" in lower case as the name of the `quick_add` source, which stays, so this change leaves it alone.

## Risks / Trade-offs

- **The gap test is a proxy.** It proves the buttons sit apart, not that the glass is split. Decision 6's measured threshold makes it fail on the merged layout; the owner's phone check (task 5.4) confirms the look.
- **"Add" appears in several places on one screen.** On card detail, the top button says "Add To Collection" and each row says "Add"; VoiceOver names the print, so each is still distinct. On the Add Cards screen, the main "Add" and the Other Prints rows' "Add {SET} #{number}" are distinct the same way.
- **A future iOS changes toolbar grouping.** The spacer is the documented way to split groups; if a later iOS draws a gap without it, the spacer stays harmless.
- **Merge conflicts with three siblings** in shared files. The edits here are single lines in each shared file, and Coordination says who keeps what.

## Review Focus

- **Labels** match Decision 1 and App Strings exactly, on screen and for VoiceOver, and nothing else changed: toasts, keys, events, "Add To Collection", "Add One More".
- **Toolbar**: the spacer shows only with both buttons; Add stays rightmost; no tint or filled style.
- **Tests**: the row pattern cannot match "Add To Collection"; `minimumGap` came from measured G0 and G1, both recorded; the toolbar test fails on the merged layout.
- **Spec delta**: each MODIFIED requirement equals the main spec's text apart from the label edits and the new toolbar sentence and scenarios; no web requirement changes.
- **The write set** names every path the tasks touch.

## Open Questions For The Owner

None. The owner's decisions page settled the labels, and the toolbar's look follows the owner's own words.

## Assumptions

- The owner's "+" icon is the SF Symbol `plus`, drawn plain in the glass button like the other bar icons.
- "Add Cards" is the screen's only new name; the docs call it "the Add Cards screen" and mention that the web calls it Quick Add where both appear.
- No UI test outside the four existing files named here looks up "Add One " or "Quick Add" (checked with a search of `src/ios` on 12/17/2026); `GrimoireTests` and the package tests reference neither label.

## Owner Approval

The Repository Owner approved the plan on 12/17/2026 on the plans page `phone-feedback-plans` (version 4), together with the other three phone feedback changes. The owner chose to commit the plans now and build later, so the build waits for the owner's go-ahead.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/17/2026) | Independent general-purpose subagent | 1: the Import And Export placement lived only in this change, which portability's builder never reads, and the leading menu is hidden on an empty collection where portability's UI test likely runs. Minor (7): attach the measured gap before the order and intersection asserts; wait for a stable frame before measuring; scope the plus lookup to the Collection bar and never use `app.buttons["Add"]` while Add Cards is open; find the Other Prints add by its Undo button; the scenario's "focused" was untested and its preconditions unstated; six files, not seven, cite the headings; `CardDetailModel.swift`'s "offers Add One" comment and `SymbolsAndPrintsTests.swift` missing from the ios.md list | Task 1.5 adds a Coordination note to portability's design; the "More" label idea dropped; tasks 3.1, 2.1, and 4.3 revised; scenario states the collection and catalog are open and drops "focused"; count fixed; `CardDetailModel.swift` comment named under Coordination |
| Plan 2 (12/17/2026) | Same reviewer | None. Minor (3): task 1.5 should also record the note's origin in portability's Review Record; task 5.1 should name the `CardDetailModel.swift` `canAdd` comment check; portability's design does not belong in the write set, since task 1.5 runs on `main` | All three applied. **No further material findings** |
| Build 1 (12/22/2026) | Fresh reviewer, T1, over the whole branch at 2fde7582 | One: tasks 2.4 and 3.4 were ticked for a split run with one failure. Minor (6): say how often the thumbnail test fails on each build; name the device behind each gap; wait for the empty collection to load; wait for keyboard focus; call the Undo jump a known defect; task 5.1 must not wait on a sibling | All applied. `pnpm ios:test` passed whole at 2fde7582; after the fixes, the three tests in the two edited files passed again |
| Build 2 (12/22/2026) | Same reviewer, over the fixes at 945a9248 | None. Minor (2): soften the row-height conclusion; put the test runs in the right order in this table | Both applied. **No further material findings** |

## Build Record

Built on 12/22/2026 on iOS 27.2 simulators.

**Failing first (task 2.1).** Against the old labels, 8 tests failed on the new lookups: `testSearchOpenAddOneAndUndo` and `testTheImageViewerKeepsTheUndoToast`; `testAddEditSplitAndCancelADelete` and `testConfirmADeleteCopyAndADeleteGroup`; `testAPrintsImageOpensTheViewerAndAddOneStillAdds`, `testChoosePrintingStacksTheThumbnailAtAccessibilitySizes`, and `testTappingAChoosePrintingRowsTextChoosesThePrint`; and `testAddTwoCardsWithReturnAndUndoTheNewest`. The new `testAnOtherPrintsRowAddsThatPrint` and `testFiltersAndAddAreSeparateButtons` failed with "No Add in the Collection bar".

**Toolbar gap (tasks 3.1 to 3.3).** On iPhone 17, with the plus icon and no spacer, G0 is 16 points; with the spacer, G1 is 20 points. The difference is 4 points, the least Decision 6 accepts, so `minimumGap` is 18. The test passes with the spacer on iPhone 17, iPhone 17e, and iPhone 18 Pro, and fails on iPhone 17 with the spacer removed ("16.000000000000057" is less than "18.0").

**Test plan (tasks 2.4 and 3.4).** The plan ran split over simulators: the unit targets alone, then the UI tests on four at once. All 23 UI tests pass, and 588 of the 589 unit tests. The one failure is `PrintThumbnailLoadingTests.thumbnailsLoadOnlyForRowsNearTheScreen`, which also failed in 4 of 10 runs of `main` (below). There is no separate count for group 2 alone. `pnpm ios:test` itself then passed on iPhone 17 at 2fde7582: 612 of 612 tests, 23 of them UI tests. After the review's edits to `CollectionToolbarTests` and `QuickAddTests`, the three tests in those two files were rebuilt, run again on iPhone 17 and iPhone 18 Pro, and passed.

**Acceptance (task 5.2).** With `main` unchanged since the branch was cut: `pnpm ios:test` as above, `pnpm validate`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate shorten-ios-add-labels --strict`, and `git diff --check` all pass.

**Two problems found that `main` already has.** Each was compared with a build of `main` on the same simulators. Neither is fixed here.

- **Undo in Add Cards returns the list to its top when no keyboard is on screen,** as with a hardware keyboard connected. It happened in 4 of 4 runs of each build with the keyboard hidden, and in none of 6 runs of each with it shown. `testAddTwoCardsWithReturnAndUndoTheNewest` passed only with the keyboard shown, so it now scrolls to the undone row again.
- **`thumbnailsLoadOnlyForRowsNearTheScreen` is unreliable on iPhone 17.** It failed in 4 of 10 runs of `main` and 7 of 10 of this branch. It jumps to the end of the lazy list by the list's estimated height; when that estimate is 15,811 points, against a settled height near 13,900, the jump lands past the last row and no thumbnail loads. The estimates seen, passing and failing, and the settled heights (13,856 and 13,941 points) are the same in both builds, which suggests the row heights do not differ; ten runs each are too few to say whether this change alters how often it fails. The file is outside this change's write set.
