## Context

`Collection/QuickAddSheet.swift` puts the Card Name `TextField` in the first row of a `Form`, which iOS draws as a `UICollectionView`. The field keeps focus the whole visit.

**The cause, traced on 12/22/2026** on iPhone 17 simulators running iOS 27.2, with a temporary probe (never committed) that logged every scroll of the list and its call stack:

1. The reader types on a hardware keyboard, scrolls down, and taps Undo.
2. When the finger lifts from that tap, UIKit switches its input source from the keyboard to touch, places its (minimized) keyboard again, and posts its "keyboard did show" notification: `_UIRemoteKeyboardsEventObserver _endTrackingForTouch:` → `UIKeyboardSceneDelegate minimize` → `TUIKeyboardTrackingCoordinator postEndNotificationOnlyWithEndFrame:…`. The scrolling swipe before the tap did not cause this in any trace.
3. The focused `UITextField` answers that notification with `scrollTextFieldToVisibleIfNecessary`, which calls `scrollRectToVisible(_:animated: true)` on the list.
4. Undo's own code starts 35 ms after that call. The list then animates from 487.7 to -9 points.

So the list changing is not the cause. Tapping plain row text, which does nothing, moved the list the same way (field from -364 to 132 points); a second tap without typing in between did not. With the on-screen keyboard shown, tapping Undo or row text posts nothing, so the list stays; tapping the Finish setting, which opens a menu, did move it (field from -572 to 159).

UIKit's disassembly shows where the observer comes from. `-[UITextField becomeFirstResponder]` ends by scrolling to the field once and then adding the field as an observer of `UIKeyboardDidShowNotification`; `resignFirstResponder` removes it with the same public call Decision 1 uses. The observer's whole method is a jump to `scrollTextFieldToVisibleIfNecessary`, so it does nothing else.

Each time the field becomes first responder, then, UIKit adds the observer. Most of those calls come with UIKit's "did begin editing" notification, but not all: an Other Prints row's Add makes the already focused field first responder again without it.

## Goals / Non-Goals

**Goals:** Undo, and any tap that does not put focus back in the field, keeps the list's place with the keyboard hidden and shown; focus, text selection, Return, and dragging stay as they are; a test that catches a return of the defect on any simulator.

**Non-Goals:** changing how the screen looks; taps whose code puts focus back in the field (an option row, and an Other Prints row's Add, refused or not), which do what they do today: an Add can bring the list back to the field (Build Record); the same UIKit behavior in other screens' forms, whose fields do not keep focus while the reader works lower down; where the status line shows. With the list scrolled down, a failed Undo's message is off screen under the field. With the on-screen keyboard shown that is already so; with it hidden, today's jump can happen to reveal it, and no longer will.

## Decisions

### Decision 1: The field stops observing the keyboard notification

`QuickAddSheet` removes the observer at two moments, with `NotificationCenter.default.removeObserver(field, name: UIResponder.keyboardDidShowNotification, object: nil)`. Removing an observer that is not there does nothing.

1. **When the field begins editing.** It receives `UITextField.textDidBeginEditingNotification`, whose object is the text field. When that field's `placeholder` is `QuickAddModel.fieldLabel` ("Card Name"), it keeps a weak reference to it, in a small private class held in `@State` so that storing it does not redraw the view. UIKit adds the observer just after posting this notification, in the same call, so the removal runs in a `Task` on the main actor. The placeholder check leaves the Full Form's fields alone, where scrolling a field into view is wanted.
2. **When the list scrolls.** `onScrollGeometryChange(for: CGFloat.self)` on the form follows the list's `contentOffset.y`, and each change removes the observer.

Neither is enough alone. The first misses an Other Prints Add, which brings the observer back without "did begin editing"; there the list's offset changes again after the observer is added, because UIKit scrolls the list to the field or a new status line moves it, and the second removal runs. The second alone leaves a gap when the field regains focus partway through a scroll, as after the Set picker closes: if the scroll stopped at that moment, the field would be out of view with the observer in place. That case does post "did begin editing", so the first covers it. A comment in the code says all this.

Only public API is called. Only the scroll that a keyboard notification causes goes away: the one UIKit does each time the field becomes first responder stays, so Return still brings the field back into view.

The trial build measured below had only the second removal; the second plan's trial had only the first. Task 2.4 measures the two together. Measured on two iPhone 17 simulators, one with the keyboard hidden and one with it shown. The keyboard's frames were logged; "hidden" is confirmed for each step except the two that tap the field, because tapping the field brings the on-screen keyboard up. In the first row, a probe posted the notification itself after the list was scrolled down, so that today's code is seen to jump each time:

| Check | Today | With the fix |
| --- | --- | --- |
| Notification after doing nothing, tapping an option, Add, Full Form and Cancel, tapping the field, and double-tapping it; hidden and shown | 12 of 12 jump to the field | 0 of 12 move |
| The same after the Finish menu, an Other Prints Add, and the Set picker | not measured | 0 of 6 move |
| Undo, keyboard hidden | jumps to the top | field from -365 to -352 (the undone row gets shorter) |
| Undo, keyboard shown | stays | stays at -533 |
| Return with the field scrolled away, hidden and shown | field back at 132 | field back at 132 |
| Upward drags starting on the field that scroll the list | 12 of 12 | 12 of 12 |

Rejected:

- **Give the field its own scroll view,** since UIKit scrolls only the nearest one with scrolling enabled. The first plan chose this. The list stayed put, but the wrapper took 6 of 12 upward drags that started on the field (12 of 12 with its drag recognizer off), so the list did not scroll, and Return stopped showing the field.
- **Remove the observer only when the field begins editing.** The second plan chose this. It misses the calls that come without "did begin editing", and a unit test trial showed the jump come back after one.
- **Remove it when the scroll phase changes** (`onScrollPhaseChange`). It worked for finger scrolls but does not see a scroll made in code, so a unit test could not hold it.
- **Pin the field above the list.** It ends the problem with no knowledge of UIKit's insides, but it changes how the screen looks and takes room from the list. That would be the owner's choice, not a fix's.
- **Save the list's position and put it back.** It fights an animation already under way, so the list would visibly move.
- **Drop focus when the reader scrolls or taps Undo.** The field must keep its focus.

### Decision 2: A unit test posts the notification

`AddCardsScrollTests` hosts `QuickAddSheet` in a 402 × 300 point window, as `PrintThumbnailLoadingTests` hosts card detail. It waits, at most 10 seconds, until the text field is first responder and the list is laid out, making its window key again on each check, because another suite may have taken the key window; if the wait times out, it fails and says so. It scrolls the list down 90 points, animated as in the trial, so the field is partly out of view, waits until the offset has stopped changing, posts the public `UIResponder.keyboardDidShowNotification`, waits 0.8 seconds, and checks that the list's offset did not change. On today's code it moves from -26 to -55 on both simulators; with the fix it stays at -26. The test runs twice, the second time calling `becomeFirstResponder()` on the focused field before the scroll, which brings the observer back.

A control in the same file does the same to a plain `Form` with a focused `TextField` and enough rows to scroll, and expects that list to move. If a later iOS stops scrolling on this notification, the control fails, which says the fix and both tests can go, instead of the first test passing without testing anything. The suite is serialized, because each test needs the key window.

### Decision 3: What the UI test checks

`testAddTwoCardsWithReturnAndUndoTheNewest` drops the workaround and its comment. After the scroll settles, it records the older row's position, taps Undo, waits for "Removed", and checks without scrolling that "Removed" is hittable, that the older row moved by less than 44 points (the undone row loses its button and gets about 12 points shorter), and that the field still has keyboard focus. Undo is the first tap after typing, so the test reproduces the defect when the keyboard is hidden.

## Interfaces Consumed

- `QuickAddModel.fieldLabel`, which is the text field's placeholder.
- `Fixture.eventLog()`, `ScratchFolder`, `OfflineScryfallTransport`, and `FixedNetworkStatus` in the tests.

## Interfaces Produced

None outside `QuickAddSheet`.

## Coordination

No active change names `QuickAddSheet.swift`, `QuickAddTests.swift`, or "Phone Quick Add" in its write set or delta spec (checked 12/22/2026). `PrintThumbnailLoadingTests.swift` belongs to another session's fix and is not touched.

## Risks / Trade-offs

- **The fix relies on how UIKit registers this observer.** If a later iOS changes that, removing it does nothing and the old jump returns, no worse than today; the unit test then fails.
- **The removal runs on each frame of a scroll.** It is one lookup in the notification center. Task 2.4 checks that the list still scrolls as before.

## Review Focus

- The two removals reach only the Card Name field, and between them no path leaves the list away from the field with the observer in place.
- Return, focus, selection, and dragging are as before.
- The unit test fails on today's code and passes with the fix; the control moves.
- The spec delta equals the main spec's text apart from the new sentence and scenario.

## Assumptions

- A simulator with `AutomaticMinimizationEnabled` set stands in for a phone with a hardware keyboard. The traced path starts from the switch between keyboard and touch input, which a real keyboard also causes.

## Owner Approval

The Repository Owner approved the plan on 12/22/2026: put it on `main`, claim its files, and build it on its own branch. Merging the fix needs a separate OK.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/22/2026) | Independent general-purpose subagent | 1: the field also scrolls into view when it regains focus after the Set picker or Full Form, which the plan neither stated nor tested. Minor (6): the Return and unit tests could pass without testing anything; the swipe did not trigger the cause; the drag check had no method; VoiceOver was not mentioned; a foil refusal's message belongs in Non-Goals | Measuring those flows showed that the wrapper takes half the drags that start on the field. Decision 1 replaced: the observer is removed and there is no wrapper, so layout, VoiceOver, drags, and Return are untouched and the explicit scroll on Return is gone. Unit test control and wait added; cause and Non-Goals corrected |
| Plan 2 (12/22/2026) | Same reviewer | 1: the "hidden" run behind "those add no observer" had the keyboard showing, and it skipped the menus, the Set picker, and Other Prints. Minor (3): the jump also happens with the keyboard shown, on tapping Finish; no task rechecks Return, dragging, or the Set picker; `.serialized` does not keep other suites from taking the key window | Rerun with the keyboard's state logged. Other Prints' Add does bring the observer back, so Decision 1 now removes it on each scroll; every flow was measured again. Context, spec sentence, Non-Goals, Decision 2, and task 2.4 corrected |
| Plan 3 (12/22/2026) | Same reviewer | 1: "any other tap that adds nothing" is broader than the fix, because an option row and a refused foil Add put focus back in the field. Minor (3): the scroll removal alone leaves a gap when the field regains focus partway through a scroll; a UI test cannot post to the app's notification center; Decision 2 did not say how the test scrolls | Spec sentence narrowed to Undo; Goals, Non-Goals, and proposal to taps that do not put focus back in the field. Decision 1 also removes the observer when the field begins editing. Decision 2 and task 2.4 corrected |
| Plan 4 (12/22/2026) | Same reviewer | No further material findings. Minor (2): task 2.4 could fail on a correct result; the mid-scroll gap leaves the field fully out of view | Both corrected |
| Implementation (12/22/2026) | A second independent general-purpose subagent, T1 | No further material findings. Minor (2): the stated reason for the second removal missed a refused foil Add with the keyboard shown; the unit test did not take the key window back just before posting. Not measured: a letter typed with the field scrolled away | Both corrected; the refused Add and the typed letter measured (Build Record). The confirmation pass: no further material findings; its two wording points in the Build Record are corrected |

## Build Record

All runs on 12/22/2026, iPhone 17 simulators, iOS 27.2.

**Hiding the keyboard needs one more step while Xcode's Device Hub is open.** A simulator starts with a hardware keyboard attached, which is what keeps the on-screen one hidden. Device Hub was opened during the build, and from then on that keyboard was detached about a second after each boot, so the on-screen keyboard showed although `AutomaticMinimizationEnabled` was set. The first two "hidden" runs of the new UI test passed on the old code for that reason and are not counted. Hidden runs since then use the copies Xcode makes for parallel testing (`-parallel-testing-enabled YES -parallel-testing-worker-count 2`, with at least two test classes), where the keyboard stays attached. A probe test beside them read the keyboard's top edge: 918, below the 874-point screen, when hidden, and 590 when shown.

**Before the fix (2.1, 2.2)**

| Test | Keyboard hidden | Keyboard shown |
| --- | --- | --- |
| `theAddCardsListStaysPut`, once and again | not run | fails, moved -29 points in both cases |
| `aPlainFormJumpsToItsField` (control) | not run | passes |
| `testAddTwoCardsWithReturnAndUndoTheNewest` | fails: "Removed" is out of view | passes |

The probe beside the hidden UI run saw Undo move the field from -365 to 144.

**With the fix (2.3, 2.4)**

| Check | Keyboard hidden | Keyboard shown |
| --- | --- | --- |
| `AddCardsScrollTests` and `QuickAddTests` | 4 of 4 runs pass | 4 of 4 runs pass |
| Undo, field position | -365 to -352 | -488 to -488 |
| Return with the field scrolled away | -278 to 132 | -488 to 132 |
| Upward drags starting on the field that scroll the list | 6 of 6 | 6 of 6 |
| A letter typed with the field scrolled away | -278 to 193 | -500 to 193 |
| Notification posted right after a refused foil Add, with no scroll between | no evidence: the Add itself brings the list back to the field (116) | stays at -540; without the fix, jumps to 132 |
| Posted notification after a scroll, an Other Prints Add, and the Set picker | stays away from the field in all 3 | stays away from the field in all 3 |

After the review's corrections, the final code passed the same 4 of 4 runs each way. Its hidden runs used the same copies, without the probe beside them.

The same temporary build with the removal switched off, to compare with today: the posted notification brought the field back to 132 both ways, and Return, a typed letter, and drags gave the same results. The two taps that put focus back in the field did the same with and without the fix:

| Tap, field scrolled away | Keyboard hidden | Keyboard shown |
| --- | --- | --- |
| Option row | list stays | list stays |
| Refused foil Add in Other Prints | back to the field (116) | moves about 50 points; the field stays out of view |

**Acceptance (3.2)**

| Check | Result |
| --- | --- |
| `pnpm ios:test` on the final code | passes, 614 tests |
| `pnpm ios:test` after merging `main` with the image viewer | passes, 633 tests |
| `AddCardsScrollTests` and `QuickAddTests` after that merge, keyboard hidden | 1 of 1 run passes |
| `pnpm validate` on the final code, before that merge, which brought only iPhone code and documents | passes |
| `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate keep-add-cards-list-in-place --strict`, `git diff --check` | pass |
