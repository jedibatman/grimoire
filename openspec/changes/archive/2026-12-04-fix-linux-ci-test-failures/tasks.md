Status: plan review closed and claimed 2026-12-04; built and reviewed on `change/fix-linux-ci-test-failures/1`, merged into `main` as `d2c64cfd`, proven on Linux by CI run 47351137613, and archived with spec sync 2026-12-04.

Rules:
- One contributor builds the change on `change/fix-linux-ci-test-failures/1`, cut from `main` after the orchestrator claims `write-set.json`.
- Tests run only in disposable stacks: the integration tests' own containers, the release browser harness, and `grimoire-validate` through `pnpm validate`. Never `grimoire-app`. Nothing is pushed.
- Before the commit: `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-linux-ci-test-failures --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (two rounds, closed 2026-12-04)
- [x] 1.3 The orchestrator lands the plan on `main`, sets `write-set.json` to `building`, and claims it with `pnpm change:claim fix-linux-ci-test-failures`. Landed as `e9dde4d1`, claimed as `fd303459`

## 2. Fixes

- [x] 2.1 `SpaHostingTests`: move `/Index.html` and `/INDEX.HTML` out of `ShellIsServedWithRevalidationForDefaultFileAndFallback` into `ShellFileInAnotherCaseIsServedOnlyWhereTheFileSystemIgnoresCase`, which takes its expectation from `File.Exists` under the requested name and keeps every original assertion where the file is found; add the clarifying sentence to `docs/architecture.md` SPA Hosting (design Decision 1)
- [x] 2.2 `PlaytestActions.vue`: give `.choice-field` `grid-template-columns: minmax(0, 1fr)`; in `playtest-accessibility.e2e.ts`'s table test, add a step that appends an option of about 90 characters to the target select and calls `expectNoHorizontalOverflow` (design Decision 2)
- [x] 2.3 `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.APricingRefreshAtOrBeforeTheCaptureIsNotReported`: read the clock once (design Decision 3)

## 3. Evidence And Review

- [x] 3.1 Red and green: run `SpaHostingTests` in the `mcr.microsoft.com/dotnet/sdk:11.0` image and on macOS, and `e2e/playtest-accessibility.e2e.ts` against Linux Chromium with DejaVu Sans as the sans-serif fallback and on macOS, each before and after the fix. Record the results in the design
- [x] 3.2 Local: `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; record them in the design
- [x] 3.3 Independent implementation review until no material findings remain, recorded in the design. Commit, and ask the orchestrator to merge
- [x] 3.4 After the merge, pull request jedibatman/grimoire#3's branch merges `main` (CI on `main` still uses `ubuntu-latest` until slice E lands), and the next CI run the owner approves shows the five tests passing on Linux. The dashboard flake's proof is design Decision 3, not a run. Then archive with spec sync. Run 47351137613 on `524a7dfe` (slice E with `main` at `d2c64cfd` merged in) passed 14 of 14 jobs; design Evidence lists the five tests
