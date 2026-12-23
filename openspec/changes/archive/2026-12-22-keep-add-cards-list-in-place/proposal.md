## Why

On the iPhone's Add Cards screen, when no on-screen keyboard shows (as with a hardware keyboard connected), tapping Undo on an Added This Visit row works but sends the list back to its top, so the reader loses their place. The build of `shorten-ios-add-labels` found it on 12/22/2026: 8 of 8 runs with the keyboard hidden, none of 12 with it shown. `main` already had it.

The cause is now known (design, Context). It is not Undo: the first tap anywhere in the list after typing does it, and with the on-screen keyboard shown, tapping the Finish setting does too. iOS reacts to that tap by announcing its keyboard again, and the focused text field answers by scrolling the list back to itself.

**Status: approved on 12/22/2026; built, reviewed, and merged into `main` 12/22/2026; archived.**

## What Changes

- In the Add Cards list, Undo leaves the list where it is, whether or not the on-screen keyboard shows. So does any other tap that does not put focus back in the Card Name field, such as one on plain row text or the Finish setting.
- Unchanged beside it: Return still brings the Card Name field back into view, and the field still keeps focus and selects its text after each add.
- `testAddTwoCardsWithReturnAndUndoTheNewest` loses its scroll-back workaround and checks that the list stays put. A new unit test reproduces the defect on any simulator, because with the on-screen keyboard shown, as in the normal test run, Undo does not trigger it.
- **Unchanged.** How the screen looks, its labels, notices, events, stored settings, and data.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: "Phone Quick Add" says that Undo keeps the list's place.

## Impact

- **App:** `Collection/QuickAddSheet.swift` only. `QuickAddModel.swift` does not change.
- **Tests:** `GrimoireTests/Collection/AddCardsScrollTests.swift` (new) and `GrimoireUITests/QuickAddTests.swift`.
- **Docs, migrations, events, dependencies, web app:** none.
