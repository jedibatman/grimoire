## Context

`SearchPerformanceTests` guards how long a reader waits for search. The gate comes from the archived design of `add-ios-catalog-and-collection` (Global Constraints, Performance): a two-token prefix search's first page, and a browse by Rarity = common, each under 500 ms on the simulator. No requirement in `openspec/specs/ios-application/spec.md` states it. When it was written, the text searches took 40 and 237 ms inside a full `pnpm ios:test`, and the first page of the browse took 79 ms alone and 228 ms in a full run. The app had about 40 unit tests when the text figures were taken; it now has about 360.

The tests timed it with a clock on the wall. They run in `GrimoireTests`, about 360 Swift Testing tests in one process, all started at once.

### Where The Time Goes

A probe marked every SQLite statement of a search with the time, and with the processor time and instruction count of its thread. All of a search's reads run in one block on one thread, from BEGIN to COMMIT. Times in ms, on a 14-core Mac, 12/24/2026. The runs alone are three, made while the Mac was still settling from other work; no other test ran beside them:

| Search | Run Alone: Elapsed | Run Alone: Work | Three Whole Runs At Once: Elapsed | Three Whole Runs At Once: Work | Instructions, Millions |
| --- | --- | --- | --- | --- | --- |
| `li bo`, first page | 6 to 49 | 6 to 14 | 39 to 113 | 15 to 16 | 68 to 89 |
| `of th`, first page | 19 to 190 | 19 to 45 | 293 to 471 | 70 to 77 | 215 to 303 |
| Common, first page | 84 to 143 | 80 to 108 | 166 to 168 | 138 to 163 | 767 to 806 |
| Common, offset 500 | 74 to 95 | 74 to 89 | 99 to 184 | 98 to 152 | 764 to 778 |

- **The gate's own reading in those same three crowded runs** was 470, 641, and 657 ms for the first page of common, and two of the three runs failed on it.
- **The work is the same however busy the Mac is.** The instruction count of the browse moves by 5%. Its processor time can nearly triple (80 ms alone, 234 ms in the worst crowded run), because a busy Mac runs the thread on slower cores and shares its memory.
- **The rest is waiting.** Most of it falls inside the read, where the thread loses its core. Up to 94 ms more falls after the read, where the test waits for a turn to carry on.
- **The first run after an install also waits for the disk.** `of th` then spent 153 of its 186 ms in one wait. Later runs of the same install took 19 ms.

## Goals / Non-Goals

**Goals:** the tests fail when search does too much work, and pass on a busy Mac when it does not.

**Non-Goals:** a tighter limit, a higher limit, retries, a speed target on a phone, and any change to the app.

## Decisions

### Decision 1: Hold Processor Time, Not Elapsed Time, To 500 ms

On a calm Mac, with the catalog already read from the disk once, the two are nearly equal (80 against 84 ms), so the gate trips at the same slowdown as before. On a busy one, only the work counts.

This relaxes the archived budget. A sleep, a lock, or a slow disk no longer counts, and the old gate would catch those on a calm Mac. The disk is the real loss: right after an install, `of th` took 186 ms with 32 ms of work, so the old gate would have tripped there at about 3 times that time and the new one trips at about 16 times that work. Apart from the disk, `CatalogSearch` makes one read and waits for nothing in these tests. In the app it can also queue behind other reads of the same catalog, which neither gate sees.

Alternatives:

- Count instructions. This is the steadiest measure, but it needs a private system call, and the limit would no longer be a time.
- Keep elapsed time and run the two tests in a target of their own. Other simulators and other programs still slow them.
- Take the best of several elapsed times. This is a retry by another name, and a crowded run lasts longer than the attempts.
- Raise the limit. This moves the failure to a busier Mac and lets a slower search pass.

### Decision 2: Measure Both Places The Search Runs

The reads run on the catalog's database queue. A GRDB statement trace, set by the test on its own connection, reads the thread's processor time at each BEGIN and COMMIT and adds up the reads, so a search split into several reads is still counted. A read outside a transaction, on another connection, or rolled back is not.

The Swift code around the reads runs wherever the task runs. The test gives the search a task executor of its own, one serial queue that adds up each job's processor time. So slow Swift code after the read is counted too. Work that a search hands to a detached task, a queue, or an actor with an executor of its own is not. Search does none of that today.

### Decision 3: A Gate That Sees Nothing Fails

Each measured search checks that it saw time in the reads and time outside them. If GRDB or `CatalogSearch` changes so that the trace sees none of its reads, the test fails instead of passing on zero.

## Risks / Trade-offs

- [A busy Mac can nearly triple the processor time] → The largest of 132 crowded readings is 234 ms, 47% of the limit; see Evidence.
- [The gate is loose: `of th` passes with ten times its reads, and `li bo` with sixty] → The same as before this change on a calm Mac. A tighter limit is now possible, because the readings are steady, but it is a new budget and the owner's to set.

## Evidence

All on 12/24/2026, on simulators made for this change (two iPhone 17, one iPhone 17e, iOS 27.2).

| Run | Result |
| --- | --- |
| Before: whole `GrimoireTests`, three simulators at once, load average 939 | 2 of 3 runs failed on the gate. The third failed on `aPlainFormJumpsToItsField`, which `fix-ios-test-flakes` fixes |
| After: the same, 30 runs, ten in a row on each simulator, load average 36 to 168 | 30 of 30 passed whole |
| After: the same with 28 more busy processes on the 14 cores | 3 of 3 passed whole |
| Full `pnpm ios:test` on one iPhone 17, three runs | The search tests passed in all three. The third run passed whole (exit 0): 358 app unit tests, 49 UI tests, and the package tests. The first two each failed on one other test, below |

The 30 and the 3 runs were built with the test files of `fix-ios-test-flakes`, which reached `main` that afternoon, so they ran the same app and tests as this change on `main` at `7c25a01f`; only a comment has changed since.

The two failed full runs:

- The first did not have those files, and failed on `aPlainFormJumpsToItsField` alone, the test they fix.
- The second had them, and failed on `PortabilityUITests/testExportBackupOffersAFile` alone: its one tap on the file exporter's Cancel had no effect, and the exporter stayed open. This change does not touch that test or the app, so it is left for a change of its own.

The 30 runs were less crowded than those of `fix-ios-test-flakes` (load average 240 to 990). The old gate would still have failed 3 of them, the first run on each simulator, where some of the wait may be for the disk; its reading reached twice the limit. The gate's readings in those 30 runs, in ms:

| Search | Work | Elapsed |
| --- | --- | --- |
| `li bo`, first page | 7 to 26 | 14 to 702 |
| `of th`, first page | 30 to 71 | 33 to 373 |
| Common, first page | 105 to 234 | 113 to 1,046 |
| Common, offset 500 | 79 to 147 | 80 to 168 |

Search made slower on purpose, the two tests alone, in ms of work. `li bo` does so little that even 60 times its reads stays just under the limit; `of th` is what fails that test:

| Slowed | `li bo` | `of th` | Common, First Page | Common, Offset 500 | Result |
| --- | --- | --- | --- | --- | --- |
| Each statement run 10 times | 82 | 223 | 830 | 720 | The browse test failed |
| Each statement run 60 times | 488 | 1,377 | 5,786 | 5,400 | Both tests failed |
| 2 seconds of Swift work after the read | 2,010 | 2,016 | 2,099 | 2,075 | Both tests failed, on all four searches |

**The merge.** The Repository Owner approved the merge into local `main` on 12/24/2026; it is `9309298e`. Nothing under `src/ios` had changed on `main` since the full `pnpm ios:test` run that passed. On the branch with the current `main` merged in, `pnpm validate` passed in 13m44s, as did `pnpm check:naming` and `pnpm check:write-set --change gate-search-by-processor-time`.

## Review Record

| Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- |
| Plan and implementation 1 (12/24/2026) | Independent general-purpose subagent | 3, all in the documents: the change relaxes the archived budget and did not say so; the coverage claims were wider than what is measured; "the same slowdown as before" is false for the first search after an install. No code findings. Minor: table ranges, how loose the gate is, wording | The proposal names the relaxation and leaves it to the owner; the requirement, design, guide, and comment say what is not counted; the claim is limited and the disk wait stated; figures corrected |
| Plan and implementation 2 (12/24/2026) | Same reviewer | None. Minor: which runs the old gate would have failed, `li bo` under the slow-down, which borrowed test files matter, one pair of figures from separate executions | Corrected. No further material findings |
