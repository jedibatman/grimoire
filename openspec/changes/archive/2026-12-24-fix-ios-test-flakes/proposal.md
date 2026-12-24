## Why

A full `pnpm ios:test` run can end red although the app is fine. Four tests, or groups of tests, cause it, each through a fault of its own in the test (measured on `main` at `575a287e`, 12/24/2026):

- **`CardDetailTests/testTheTappedRowStaysPutAtALargerTextSize`** failed in 5 of 30 runs. One scroll moves further than the two rows it looks for have room to, so it can step past the only place where both show.
- **The waits in `QuickAddModelTests`** and nine other suites give up after 5 seconds on the wall clock. The unit tests share one main actor, and in a full run those 5 seconds can hold as few as 7 looks at the condition. In 15 unit runs, 3 such waits ran out, failing 2 runs.
- **`QuickAddTests`** failed in 5 of 5 runs of both tests on an iPhone 17e. `swipeUp()` starts at a set share of the screen's height, which on that phone is on the keyboard, so the list never moves.
- **`AddCardsScrollTests/aPlainFormJumpsToItsField`** failed in 4 of the same 15 unit runs, although `add-ios-collection-portability` had fixed another cause. The on-screen keyboard's own "did show" can come 2 seconds after "will show", in the middle of the test's scroll, and moves the list first.

**Status: approved by the Repository Owner, built, reviewed, and merged into local `main` 12/24/2026; archived. Not uploaded to GitHub.**

## What Changes

- **Card detail:** the scroll helper aims the shown print's row and the one below it at the middle of the screen with a slow drag, up or down, instead of always moving by the same drag. A slow drag does not fling.
- **Unit test waits:** `waitUntil` counts its own looks, 500 of them 10 ms apart, instead of seconds. On an idle main actor that is the same 5 seconds. Three waits in `AppModelTests` with a 5 second limit of their own use it too.
- **Add Cards:** both tests drag inside the list, between the title bar and the keyboard. The Other Prints test also taps a print other than the option's own, because it passed with an app that added the wrong print.
- **Add Cards list tests:** `AddCardsScrollTests` keeps the on-screen keyboard down, as a hardware keyboard does. The defect it guards needs a hardware keyboard.
- **Guide:** `docs/development/ios.md` says how a test waits and scrolls on a shared simulator.

No retry is added, and no limit in seconds is raised. The unit test wait can take longer than 5 seconds in a crowded run, but it stays bounded and still fails. No app code, package, schema, or CI changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `ios-application`: gains "iPhone Tests Pass On A Busy Simulator And A Small Phone".

## Impact

- **Files:** four Swift test files and one guide, in `write-set.json`.
- **Coordination:** `add-ios-card-scanning` (building) shares `AppModelTests.swift`, `AddCardsScrollTests.swift`, and `ios.md`. Its edits there are on other lines.
- **Not in scope:** see the design's Known Remaining.
