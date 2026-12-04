## Why

`track-and-shorten-validation` slice E moved CI onto pinned `ubuntu-24.04` runners (pull request jedibatman/grimoire#3). CI now finishes in about 19 minutes, but its run on 2026-12-04 at 12:16 UTC failed five tests that pass on the owner's Mac, and slice E's "no failures" acceptance waits on them. A sixth test flakes anywhere. The diagnoses are in `track-and-shorten-validation`'s design (Slice D flakes, and Decision 13's note on the 503s) and are confirmed in this change's design:

- **Two `SpaHostingTests` rows** expect the shell for `/Index.html` and `/INDEX.HTML`. Only a case-insensitive file system serves them: the SPA fallback skips paths with a file extension, and Linux's static-file lookup is case-sensitive. The rows assumed macOS.
- **Three playtest accessibility rows at 390 pixels** fail because the "Target permanent" select is 361.6 pixels wide in DejaVu Sans, the runner's sans-serif fallback, and pushes the document to 413 pixels. A user on Linux would scroll sideways. This is a real layout bug.
- **`APricingRefreshAtOrBeforeTheCaptureIsNotReported(refreshHoursAgo: -3)`** reads the clock twice; a second boundary between the reads puts the "same second" refresh one second after the capture.

**Status: plan review closed after two rounds and claimed 2026-12-04; built, validated, and reviewed (design, Evidence and Implementation Review). Merged into `main` as `d2c64cfd`, proven on Linux by CI run 47351137613, and archived with spec sync 2026-12-04.**

## What Changes

- **SPA test.** The two letter-case rows leave the shell theory for their own theory, which asks the web root's file system whether it finds the file under that name: where it does, the answer is the shell with every original assertion; where it does not, it is never the shell. The hosting pipeline does not change, because the release runs on Linux, where these paths were never served, and no spec promises them. One sentence in `docs/architecture.md` says so (design Decision 1).
- **Playtest layout.** The action form's select field gets a `minmax(0, 1fr)` column, so the global `select { max-width: 100% }` holds the select to the form. The table accessibility test adds a step that injects an option far wider than the form, so the check no longer depends on the machine's fonts and fails on a Mac without the fix (design Decision 2).
- **Dashboard test.** The test reads the clock once (design Decision 3).

No route, response, status code, schema, or dependency changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `vue-frontend-application`: "Accessible Responsive Baseline" keeps its text and gains a scenario: a select option wider than the playtest action form at 390 pixels narrows to the form, whatever the font.

## Impact

- **Frontend:** `src/frontend/src/features/playtest/PlaytestActions.vue`, one scoped style rule.
- **Tests:** `tests/Grimoire.Server.IntegrationTests/Http/SpaHostingTests.cs`, `tests/Grimoire.Server.IntegrationTests/Analytics/Dashboard/DashboardSnapshotStatusAndFreshnessPostgreSqlTests.cs`, and `src/frontend/e2e/playtest-accessibility.e2e.ts`.
- **Documentation:** one sentence in `docs/architecture.md` (SPA Hosting), shared with `track-and-shorten-validation`.
- **Follow-up:** nine other `.field` selects share the layout pattern (design Non-Goals); none failed.
- **Coordination:** no owned file overlaps `track-and-shorten-validation`, the only change `building`; both share `docs/architecture.md`. Its task 6.6 (the 503 diagnosis) can cite this change; the orchestrator owns that ledger.
- **Unchanged:** the hosting pipeline, `README.md`, CI, the Compose topology, and the `grimoire-app` project.
