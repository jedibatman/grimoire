## Why

The two tests in `SearchPerformanceTests` fail on a busy Mac although catalog search is fine. They hold a search to 500 ms of elapsed time, and they run beside about 360 other unit tests in one process. In a crowded run most of the elapsed time is waiting for other work: in one, browsing by Rarity = common took 1,046 ms and used 142 ms of processor time (measured 12/24/2026). `fix-ios-test-flakes` saw the two tests fail in 23 of its last 30 whole unit test runs, and left them alone because the limit is a real budget.

**Status: approved by the Repository Owner, with the move from elapsed time to processor time, built, reviewed, and merged into local `main` 12/24/2026; archived. Not uploaded to GitHub.**

## What Changes

- **The gate times the search's own work.** The tests add up the processor time of the search's threads and hold that to the same 500 ms. Waiting for a turn on a busy Mac no longer counts.
- **The gate is written into the spec.** Until now it was only in the archived design of `add-ios-catalog-and-collection`. The `ios-application` spec gains it, with what it does and does not count.
- **Guide:** `docs/development/ios.md` says what the gate measures.

The limit stays 500 ms, and nothing is retried. No app code changes.

**This relaxes the archived budget, so the Repository Owner decides it.** That budget is 500 ms of elapsed time. The new gate no longer sees:

- **Waiting:** a sleep, a lock, or a slow disk. The first search after an install does wait for the disk today. Elapsed time cannot tell that waiting from a busy Mac's.
- **Work handed elsewhere:** a detached task, another queue, or a read outside a transaction or on another connection. Search does none of this today.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `ios-application`: gains "Catalog Search Speed Gate".

## Impact

- **Files:** one Swift test file and one guide, in `write-set.json`.
- **Coordination:** `add-ios-card-scanning` (building) also edits `docs/development/ios.md`, in other sections.
- **Not in scope:** a tighter limit, a speed target on a phone, and the elapsed-time gates in the package tests, such as `SnapshotPerformanceTests`.
