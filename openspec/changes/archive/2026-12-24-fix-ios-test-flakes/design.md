## Context

`pnpm ios:test` runs the app's unit tests (`GrimoireTests`, about 360 Swift Testing tests in one process, all started at once) and its UI tests (`GrimoireUITests`, one at a time). Most unit tests are on the main actor.

Everything below was measured on 12/24/2026 on a 14-core Mac, with simulators made for this change (iPhone 17 and 17e, iOS 27.2) and other sessions' work running beside them.

### Card Detail: The Scroll Steps Past The Rows

`shownAndAnother` needed the shown print's row and the one below it wholly between the bars. At XXL they are 357 points tall in 675 points of room, so the shown row's top has to land in a range of 318 points. The drag was meant to move a third of the screen (262 points) without a fling. It flings: it usually moves 410 points, and now and then 252. The range is narrower than the usual step, so whether a stop falls in it depends on where the scrolling started.

A logged copy of the loop, 20 runs, with the shown row's top at each look (it must be from 116 to 434):

| Runs | Tops |
| --- | --- |
| 17 that found it | 1155, 745, 336 (each within 10) |
| 1 that found it | 1313, 903, 493, 242 |
| 2 that missed | 1155, 751, **499, 89**, -320 and 1155, 745, **493, 82**, -327 |

### Unit Test Waits: Seconds That Belong To Other Tests

`waitUntil` looked at its condition every 10 ms and gave up 5 seconds after it began. Each look, and each step of the work it waits for, needs a turn on the main actor. A probe in a full run counted 1 to 6 turns a second for the first 14 seconds, with single turns of up to 1.1 seconds, against 92 a second when tests run one by one. Waits that passed had used up to 4.0 of their 5 seconds in 6 looks; `aSetAndNumberTextFindsThatPrint`, the one named in the report, used 3.2 seconds in 8. It is not special: it makes more round trips than most.

### Add Cards On A Small Phone: The Swipe Starts On The Keyboard

On the 17e the keyboard, with its row of suggestions, covers the screen from about 515 points of 844. `app.swipeUp()` starts just inside it, and the list did not move in any of 7 swipes. Drags that started at 464 and 506 points moved the list by 113; drags from 540 down moved nothing. On an iPhone 17 the start usually falls just above the keyboard, and the tests passed there in 3 of 3 runs.

### Add Cards List Tests: A Late Keyboard

`AddCardsScrollTests` scrolls a list by 90 points and then posts "keyboard did show" itself. In a full run iOS's own "did show" came 1 to 3 seconds after "will show". When it fell inside the test's scroll, the plain form jumped to its field first and the test stopped with "The list did not scroll: -116.0 to -66.0", every time with those numbers.

The same keyboard most likely explains a second, rarer failure, "The field cannot scroll the list" or "The field lost focus", seen in 3 runs of earlier versions of the fix. In both that were logged, iOS gave the list room for the keyboard (a bottom inset of 375 or 390 points and no top inset), and the field ended editing about 20 ms later.

## Goals / Non-Goals

**Goals:** each of these tests passes whenever the app is right, on a busy Mac and on both phone sizes measured, and still fails when the behavior it guards is broken.

**Non-Goals:** longer timeouts, retries, running the unit tests one by one (100 seconds against 41), and any change to the app.

## Decisions

### Decision 1: Aim The Rows Instead Of Stepping

While the two rows are not both built, the helper scrolls as before. Once they are, it measures how far their middle is from the middle of the open part of the screen and drags by that, up or down, at most 0.3 of the screen's height, at XCTest's slow speed. The 20 looks stay.

The slow speed is what makes the aim exact. Moves on a 17e at XXL, in points, four rounds of each:

| Speed | Finger 253 | Finger 84 |
| --- | --- | --- |
| Default, held 0.2 or 1.0 seconds at the end | 390 to 397 | 260 to 272 |
| Slow, held 0.2 seconds | 243 | 74 |

At the default speed the drag flings however long it is held, so an aim at that speed could miss on one side and then on the other. The first version of this fix did that in 2 of 30 logged runs before it landed.

Alternatives: a smaller fixed step (the next larger row breaks it); allowing for the fling in the aim (it varies with the distance and the phone).

### Decision 2: Count Looks, Not Seconds

`waitUntil` looks up to 500 times, 10 ms apart. On an idle main actor that is 5 to 6 seconds, as before; a wait on a condition that never holds failed after 5.6 seconds. In a crowded run each look queues behind the same work as the thing it waits for, so the limit stretches with the crowd. The condition may be asynchronous, so the three waits in `AppModelTests` that had a 5 second limit of their own use it.

Alternatives: a longer limit in seconds (moves the failure to a busier Mac); continuations from the model for every settled search (test hooks in the app, and a broken app then hangs the run); serial suites (more than twice as slow).

### Decision 3: Drag Above The Keyboard

Both Add Cards tests drag from three quarters down the space between the title bar and the keyboard's frame to near its top. The suggestions row is outside the frame XCTest reports, and a quarter of the space is more than twice its height.

`testAnOtherPrintsRowAddsThatPrint` also skips the row of the option's own print. It used to tap the first row, which is that print, so it passed with an app whose Other Prints rows add the option's print.

### Decision 4: No On-Screen Keyboard In The List Tests

The defect that `AddCardsScrollTests` guards appears with a hardware keyboard, where none shows on screen. So the test gives each field an empty input view as it begins editing. iOS then posts no "did show" of its own, and the control still jumps by 40 points when the test posts one.

Waiting for the keyboard to arrive was tried first and was not enough: iOS showed the keyboard a second time while the list scrolled and laid it out again with other insets, and `theAddCardsListStaysPut` failed in 4 of 25 runs; in one more, `aPlainFormJumpsToItsField` lost its focus.

## Risks / Trade-offs

- [A broken app takes longer to fail in a crowded run] → Only then, and each wait still ends.
- [500 looks can run out if work off the main actor is slow while the main actor is idle] → The same as before the change, and not seen.

## Known Remaining

- **`SearchPerformanceTests`** compares real time with a 500 ms gate. It failed in 5 of the 15 runs before and 8 of 25 after, all with three or more simulators running, and in 23 of the 30 final runs, made at a load average of 240 to 990. It is a real budget, so this change leaves it alone, and **a full run on a Mac this busy can still end red on it**.
- **`GroupDetailModelTests`** has one 5 second limit of its own (`firstRun`), and `aBurstOfChangesReadsTheGroupOnce100MillisecondsAfterTheLast` sleeps 100 ms "to let the observation start"; the second failed once in 25 runs on the crowded Mac. `AddCardsScrollTests` (`focusedField`, `settledOffset`) and `PrintThumbnailLoadingTests` (`settledCount`) have 10 second limits, which no run reached.

## Evidence

All on 12/24/2026, load average 240 to 990 unless said. Runs of a set follow one another on one simulator, and up to three sets ran at once.

| Run | Before | After |
| --- | --- | --- |
| `testTheTappedRowStaysPutAtALargerTextSize`, iPhone 17 | 5 of 30 failed | 30 of 30 passed |
| The same on an iPhone 17e | Not run | 30 of 30 passed |
| `testAddTwoCardsWithReturnAndUndoTheNewest`, 17e | 5 of 5 failed | 30 of 30 passed |
| `testAnOtherPrintsRowAddsThatPrint`, 17e | 5 of 5 failed | 30 of 30 passed |
| Whole `GrimoireTests` target, three simulators at once | 15 runs: waits ran out in 2, `aPlainFormJumpsToItsField` failed in 4 | 30 runs: `QuickAddModelTests`, `AppModelTests`, `AppModelMembersTests`, and `AddCardsScrollTests` passed in all 30. 7 runs passed whole; the other 23 failed only on the `SearchPerformanceTests` gate |
| Full `pnpm ios:test` | Red now and then | 2 of 2 passed (exit 0), one after the other on an iPhone 17 at a load average of 4 to 9: 358 app unit tests, 49 UI tests, and the package tests |

Each test still fails when the app is broken in the way it guards:

| Broken On Purpose | Result |
| --- | --- |
| Card detail no longer holds the tapped row's place | `testTheTappedRowStaysPut…` failed: "The tapped row moved", by 27 points |
| Added This Visit lists the oldest first | `testAddTwoCards…` failed: "The newest add is not first" |
| Other Prints rows add the option's own print | `testAnOtherPrints…` failed; before this change it passed |
| Set and number search turned off | `aSetAndNumberTextFindsThatPrint` failed |
| Search results never shown for texts with a space | The waits ended after 5.6 seconds and their tests failed |
| The app no longer drops the field's keyboard observer | Both cases of `theAddCardsListStaysPut` failed; the control passed |

With the observer kept, `testAddTwoCards…` still passes on a simulator that shows its keyboard, because the defect needs a hardware keyboard; `AddCardsScrollTests` is what guards it. Its own check that Undo keeps the list's place is unchanged.

**The merge.** The Repository Owner approved the merge into local `main` on 12/24/2026; it is `25123281`. `main` had gained only npm dependency pins since the two full `pnpm ios:test` runs, so the iPhone code merged is the code they tested. On the branch with that `main` merged in, `pnpm validate` passed in 12m27s (.NET 1,710, 5,908, and 461 passed, none failed, 12 explicit tests not run), as did `pnpm check:naming` and `pnpm check:write-set --change fix-ios-test-flakes`.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan and implementation 1 (12/24/2026) | Independent general-purpose subagent | 4: the card detail aim flung past the middle and could bounce between two misses; the new requirement was wider than the tests it describes; a lost-focus failure of `aPlainFormJumpsToItsField` was not disclosed; the speed gate's failures were under-reported. Minor: unproven "every supported size" claims, the timeout wording, 10 second limits not listed, missing scenarios, an empty keyboard frame, the branch behind `main` | The aimed drag is slow, measured not to fling, and card detail also runs on the 17e; the requirement narrowed and two scenarios added; the lost focus explained from the logs; the gate's failures and the other limits listed; wording corrected; the empty frame handled; `main` brought in |
| Plan and implementation 2 (12/24/2026) | Same reviewer | None, provided the runs then under way came back clean. Minor: two figures and one word in this design | Corrected. No further material findings |
