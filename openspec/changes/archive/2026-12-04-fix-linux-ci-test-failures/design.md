## Context

CI run 47332719571 (2026-12-04 12:16 UTC, `change/track-and-shorten-validation/e`) failed integration shard 4 with two `SpaHostingTests` rows and the release browser job with three playtest rows, all at the 390-pixel viewport. Every other job passed. The owner's Mac passes all five. The dashboard flake failed two local gates (2026-12-03 18:39 and 2026-12-04 06:42), diagnosed in `track-and-shorten-validation`'s Slice D flakes table.

## Goals / Non-Goals

**Goals:** CI passes these six tests on Linux for the right reason, the tests stay meaningful on macOS, and `pnpm validate` on a Mac catches the playtest overflow from now on.

**Non-Goals:**
- Serving files other than the shell under another letter case.
- What the server answers for an unknown path with a file extension (today the fallback authorization policy answers, because no endpoint matches). That is a separate question.
- Fixing the same `.field` and `<select>` pattern in other features. Plan review found it in nine places: `CatalogListContext.vue` (the opened-set select, whose set names reach 54 characters), `CollectionCardForm.vue` (three), `AdminProductAccessSection.vue` (two), `DeckFormView.vue`, `DeckSearchPanel.vue`, and `SettingsView.vue`. None failed on Linux CI. Making `.field` itself `minmax(0, 1fr)` is the follow-up, with the full browser matrix as its evidence.

## Decisions

### 1. The SPA rows assumed macOS: fix the test, not the server

`UseSpaStaticFiles` runs `UseDefaultFiles` and then `UseStaticFiles` over a `PhysicalFileProvider`. `/Index.html` reaches the shell only when the file system finds `index.html` under that name, which APFS does by default and ext4 does not. `MapFallbackToFile` maps `{*path:nonfile}`, which skips any path whose last segment has a file extension, so on Linux no endpoint matches, the authorization fallback policy answers, and the unready test host returns 503.

Evidence that the rows assumed macOS:
- they arrived in `db3b07ee` (magic-link sign-in) beside `IsShell`'s case-insensitive check, which decides the headers once a file is served, not whether it is;
- no spec or current document promises the shell for `/INDEX.HTML`;
- the release image runs on Linux, where these paths have never been served.

Serving them would mean a rewrite middleware, a documented behavior change, and a new spec rule, for a URL no client produces. Instead the rows move to `ShellFileInAnotherCaseIsServedOnlyWhereTheFileSystemIgnoresCase`. The test asks the web root's file system whether it finds the file under the requested name. Where it does, the answer must be the shell exactly as the original rows asserted: 200, `text/html`, the marker, `no-cache`, an `ETag`, the shell's CSP, and `no-referrer`. Where it does not, the answer must not be 200 and must not hold the shell. The expectation comes from the platform, not from the response, so a Mac that stopped serving the shell, or Linux that served it, fails.

`docs/architecture.md` said shell matching ignores case, which reads as if `/INDEX.HTML` serves the shell. One sentence now says that only a case-insensitive file system answers it. This is a mechanical correction; `docs/architecture.md` is shared with `track-and-shorten-validation`.

Alternative rejected: deleting the rows, which loses the header check on case-insensitive hosts (macOS development).

### 2. The playtest select pins its grid column: give the column a zero floor

Reproduced with the CI test file run from this Mac against Chromium in `mcr.microsoft.com/playwright:v1.58.2-noble` (`PW_TEST_CONNECT_WS_ENDPOINT` with `exposeNetwork: '<loopback>'`). That image has no DejaVu, so its `sans-serif` resolves to WenQuanYi Zen Hei and the test passes, which is why a first Linux attempt did not reproduce. The GitHub `ubuntu-24.04` image ships DejaVu, and the CI failure screenshot shows DejaVu Sans. With `fonts-dejavu-core` installed, `fc-match sans-serif` gives DejaVu Sans and the test fails as CI did: document 413 pixels at a 390-pixel viewport. A diagnostic listing every element past the viewport named only the "Target permanent for Activate Voltaic Key" `<label>` and `<select>`, each 361.6 pixels wide; the select's longest option is "Grizzly Bears, controlled by Seat 1 (p1)".

Cause: `.field` is `display: grid` with an implicit `auto` column. A select's automatic minimum width is its widest option, and that minimum pins the column while it is sized; the global `select { max-width: 100% }` is a percentage, so it does not cap the select's contribution then. The fix gives `.choice-field` `grid-template-columns: minmax(0, 1fr)`: the column's floor is 0, so it takes the form's width, and the select's `max-width` holds it there. The closed select may clip a long label; the native picker shows it whole. Plan review found no other overflow source in the form: the legend wraps anywhere, radio labels wrap, the number input is capped at 10rem, buttons wrap, and `.choice` and the list items have `min-width: 0`.

A regression check that does not depend on fonts: after the "each choice kind" step, the table test appends an option of about 90 characters to the target select, then checks that the select ends inside its action form and that the document is no wider than the viewport. Without the fix it fails on macOS too (document 782 pixels), so `pnpm validate` catches it.

Scope: only the playtest action form, the one place that failed (the "small fix" rule). The other `.field` selects are a named follow-up (Non-Goals). The spec delta adds a scenario for this form only and leaves the requirement's text alone, because "without unintended horizontal scrolling" at 390 pixels already covers the bug.

### 3. The dashboard test reads the clock once

`host.Clock.NowSeconds` is the real clock cut to whole seconds. The test read it for the capture and again, after seeding, for the refresh. The test now reads it once into `now` and derives both times from it. The other `NowSeconds` pairs in the file are an hour or more apart, so a second boundary cannot flip them.

## Risks / Trade-offs

- **A clipped select label at 390 pixels.** Accepted: it is native select behavior, and the open picker shows the full label.
- **The injected option is a test-only DOM change.** It alters a Vue-owned select's options without Vue; the step only measures layout and the next step reloads the page.
- **The Linux reproduction is not the CI image.** It is Playwright's own image plus DejaVu, which reproduced CI's exact 413 pixels; the CI run after merge is the final proof.

## Evidence

Measured 2026-12-04 on the implementation over `main` at `f21d5a80`.

| Check | Before | After |
| --- | --- | --- |
| `SpaHostingTests` in `mcr.microsoft.com/dotnet/sdk:11.0` (Linux, arm64, SDK 11.0.100) | 47 passed, 2 failed: `/Index.html` and `/INDEX.HTML` expected `OK`, got `ServiceUnavailable`, as on CI | 49 passed |
| `SpaHostingTests` on macOS | 49 passed | 49 passed |
| `e2e/playtest-accessibility.e2e.ts` against Linux Chromium 1.58.2 with DejaVu Sans as `sans-serif`, before the injected-option step existed | the 390-pixel table row fails in all three schemes' runs: document 413 pixels, as on CI | 12 of 12 passed (both viewports, three schemes) |
| `e2e/playtest-accessibility.e2e.ts` on macOS, with the injected-option step | the three 390-pixel table rows fail: document 782 pixels | 12 of 12 passed |
| `DashboardSnapshotStatusAndFreshnessPostgreSqlTests` on macOS | flaked twice in 32 local gates | 11 of 11 passed in each of 3 runs |

**CI on Linux.** Run 47351137613 (2026-12-04, pull request jedibatman/grimoire#3 at `524a7dfe`, slice E with `main` at `d2c64cfd` merged in, `ubuntu-24.04`) passed 14 of 14 jobs. Its shard reports and logs show the five tests that failed in run 47332719571 passing, and the flaky dashboard row too:

| Test | Job | Result |
| --- | --- | --- |
| `SpaHostingTests.ShellFileInAnotherCaseIsServedOnlyWhereTheFileSystemIgnoresCase` (`/Index.html`, `/INDEX.HTML`) | Integration tests, shard 4 (`xunit.xml`) | Pass, both rows |
| `playtest-accessibility.e2e.ts` table rows at `mobile-390` (light, dark, stored light on a dark system) | Release browser tests 2/4 | Pass, all three |
| `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.APricingRefreshAtOrBeforeTheCaptureIsNotReported(refreshHoursAgo: -3)` | Integration tests, shard 5 (`xunit.xml`) | Pass |

The dashboard flake needs a second boundary inside a few milliseconds, so repeated runs cannot prove its absence; the proof is that the test now has one clock read (Decision 3).

## Plan Review Evidence

**Round 1** (independent general-purpose reviewer, 2026-12-04). It confirmed the three diagnoses, the SPA decision (no spec or document promises the case variants; no `README.md` or architecture change is required by `AGENTS.md`), the CSS cause, the dashboard fix, the write set, and that the delta does not touch `track-and-shorten-validation`'s requirement.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Material | The new requirement sentence ("width MUST NOT depend on the fallback font's metrics") is untestable as worded and binds every route while the fix covers one; nine other `.field` selects share the pattern | Requirement text left unchanged; one font-neutral scenario for the playtest form; the other selects named as follow-up (Non-Goals) |
| 2 | Material | The scenario named DejaVu Sans, and nothing on a Mac would catch a regression | Scenario reworded without a font; the table test now injects a 90-character option and checks overflow, red on macOS without the fix; the e2e file joins the write set |
| 3 | Material | The SPA theory chose its branch from the response status, so a Mac that stopped serving the shell would still pass; it also dropped the `text/html` and `ETag` checks | The test asks the file system which answer to expect, and its served branch keeps every original assertion |
| 4 | Minor | `docs/architecture.md` "Shell ... matching ignore case" reads as if `/INDEX.HTML` serves the shell | One clarifying sentence; `docs/architecture.md` shared in the write set |
| 5 | Minor | Task 3.4's CI proof depends on slice E's runner pin | Task 3.4 names the run |
| 6 | Minor | Record red and green for the playtest file and the Linux status code | Evidence table |
| 7 | Minor | Decision 2 described the `max-width` mechanism loosely | Reworded |

**Round 2** (same reviewer, 2026-12-04). All seven round-1 findings verified fixed. One new Minor finding: the other `.field` selects number nine, not eight; corrected here and in the proposal. No material feedback remains; plan review closed.

Local gate on the implementation before the implementation review's minor fixes: `pnpm validate` passed in 10m37s with no failures (GameRules 1,710 passed, integration 5,041 passed, server 445 passed, every browser test, the stack lane). After those fixes, which touch only the e2e file's comment, row table, and one added assertion, and one word in `docs/architecture.md`: `e2e/playtest-accessibility.e2e.ts` passed 12 of 12 on macOS and 12 of 12 against Linux Chromium with DejaVu Sans; `pnpm run frontend:check`, `pnpm check:naming`, `pnpm run check:docs`, and `pnpm check:write-set` passed.

## Implementation Review

**Round 1** (independent general-purpose reviewer, 2026-12-04). No material findings. It confirmed that the diff matches Decisions 1-3 and stays inside the write set; that `Path` in the SPA test is `System.IO.Path` and the probe asks the same file system `PhysicalFileProvider` reads, so it agrees with the server on default APFS, case-sensitive APFS, Windows, and Linux; that the e2e locator is unique, the page cannot refetch before the measurement, and the next step's reload discards the injected option; that the CSS leaves the 1440 layout unchanged; and that the evidence matches the code.

| # | Severity | Finding | Change |
| --- | --- | --- | --- |
| 1 | Minor | The e2e comment named "this Mac" and said label where the option overflows | Reworded |
| 2 | Minor | The new step was missing from the file's row table | Row added, marked as an overflow check |
| 3 | Minor | The scenario says the select narrows to the form, but the step checked only the document | The step also checks that the select ends inside its form |
| 4 | Minor | "the Linux release image's does not" was awkward | "the Linux release image's file system does not" |
| 5 | Minor | Task and review state must ride in the same commit as the code | Ticked and recorded in this commit |

No material findings remain; implementation review closed.
