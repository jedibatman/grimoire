Status: drafted and reviewed 12/24/2026; approved by the owner 12/24/2026.

Rules for every group:
- Every string, name, and number is in the design's Global Constraints and Interfaces. An implementer who finds the code differs from the design's Context, or needs a string the tables do not list, stops and reports it.
- Write the failing test first in every task that names one. A test that pins an old string changes to the new one; no assertion is dropped.
- Frontend paths are under `src/frontend/`, backend paths under `src/backend/Grimoire.Server/Features/Collection/Internal/`, and backend test paths under `tests/Grimoire.Server.IntegrationTests/Collection/`, unless they start with `docs/`.
- No new dependency and no new style token.
- Never touch the `grimoire-app` Compose project. One validate-profile stack command at a time.
- Before each commit, run `pnpm check:naming`. Commit code, evidence, and ticked tasks together, unsigned.
- Every group ends with `pnpm run frontend:check` passing, and has one independent review before the next starts.

Review tiers: group 2 T1; group 3 T1; group 4 T2; group 5 T2; group 6 T1; the whole change T2.

## 1. Plan Approval

- [x] 1.1 `pnpm exec openspec validate safe-collection-edits --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check` pass
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record
- [x] 1.3 The Repository Owner approves the plan, including building before `deck-builder-loop` archives, not splitting the shared test files, and adding a merge step to that change's plan (design, Decision 7); record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main` as `planned`. Check that `change/deck-builder-loop/a` is still paused and still changes none of the files this change shares except the two generated contracts (design, Decision 7); if not, split the files that Decision names first. Then set `building`, claim with `pnpm change:claim safe-collection-edits`, and cut `change/safe-collection-edits/a`. On `change/deck-builder-loop/a`, add a first step to group 4 of that change's `tasks.md`: merge `main` before editing any shared file

## 2. Count Different Cards

Review tier: T1.

- [x] 2.1 `CollectionRuleTests.cs`, failing first, then `Rules/CollectionDifferentCardsProductRule.cs`. Cases: two prints of one Oracle card count once; two groups of one print count once; print-less groups count per game and name, ignoring case; the same name in two games counts twice; no groups count 0
- [x] 2.2 `CollectionReadPostgreSqlTests.cs` and `CollectionLookupPostgreSqlTests.cs`, failing first, then `Reading/CollectionReadServices.cs`, `Reading/CollectionSummaries.cs`, and `Reading/CollectionRepresentations.cs` (`different_cards` after `unique_cards`). Cases: the "Count different cards" and "Keep the count when a condition is corrected" scenarios; the count covers the whole collection under a search. Update the recorded unsearched answer in `CollectionLookupPostgreSqlTests.cs`, the member list in `CollectionRoundTripSuite.cs`, the two constructors in `CollectionTransportDoubles.cs`, and `CollectionTransportOutcomeTests.cs`
- [x] 2.3 Run `pnpm contract:regenerate`; show that `grimoire-public.json` is unchanged. Add the member to the statistics in `src/app/collectionFixtures.ts`, `src/app/shellTesting.ts`, `src/app/home.test.ts`, `src/app/collectionList.test.ts`, `src/api/collection.test.ts`, and `src/features/collection/presentation.test.ts`
- [x] 2.4 Evidence: `dotnet test --project tests/Grimoire.Server.IntegrationTests` filtered to the `Collection*`, `OpenApi*`, and `Analytics*` namespaces, `dotnet test --project tests/Grimoire.Server.Tests -c Release`, and `pnpm run frontend:check` pass

## 3. Plain Words And Commas

Review tier: T1. Consumes `different_cards`.

- [x] 3.1 `src/shared/numbers.test.ts`, failing first, then `src/shared/numbers.ts`. Cases: 0, 999, 1,000, 11,718
- [x] 3.2 `src/features/collection/presentation.test.ts` and `importExportPresentation.test.ts`, failing first, then `presentation.ts` and `importExportPresentation.ts` (design, Copy Changes). Cases: a count above 999 in every function there that prints one, the replace and another-account dialogs and the export summary included; `formSubtitle` for pack and single card with and without a print
- [x] 3.3 `src/app/collectionList.test.ts`, `collectionLookup.test.ts`, `collection.test.ts`, `collectionImport.test.ts`, and `src/features/collection/productEvents.test.ts`, failing first, then `CollectionListView.vue`, `CollectionDetailView.vue`, `CollectionDeleteDialog.vue`, `CollectionFormView.vue`, `CollectionCardForm.vue`, `CatalogListContext.vue`, `ManaBoxImportPreview.vue`, `OwnedCount.vue`, `CollectionQuickAddView.vue`, and `AnalyticsPanel.vue`. Cases: the "Read the collection summary", "Read a card page", and "Finish a ManaBox import" scenarios, the Collection List Search scenarios with their new text, and an import preview row of 1,000 copies
- [x] 3.4 `src/app/home.test.ts` and `src/app/catalog.test.ts`, failing first, then `src/features/home/SignedInHome.vue` and `src/features/catalog/CatalogListView.vue`
- [x] 3.5 `src/features/analytics/AnalyticsDashboardView.test.ts` and `src/app/analytics.test.ts`, failing first, then `src/features/analytics/` (`index.ts`, `presentation.ts`, `AnalyticsDashboardView.vue`) and the denial message in `src/shared/session.ts`
- [x] 3.6 Change the pinned strings in `e2e/accessibility-matrix.e2e.ts`, `admin-analytics.e2e.ts`, `analytics-dashboard.e2e.ts`, `collection-analytics.e2e.ts`, `collection-journeys.e2e.ts`, `collection-lookup.e2e.ts`, `glossary.e2e.ts`, and `home.e2e.ts`
- [x] 3.7 Evidence: `pnpm run frontend:check` passes, and a search of the four features' visible text for every word "Plain Collection Wording" bans finds none; record the search and its result in the design

## 4. Ask Before Copies Are Removed

Review tier: T2: it decides when a save may delete copies.

- [x] 4.1 `src/features/collection/formState.test.ts` and `presentation.test.ts`, failing first, then `copiesRemoved`, `detailsChanged`, `removeQuestion`, `removeDetail`, `removeLabel`, and `savedMessage`. Cases: every row of the design's Edit Form Strings; `copiesRemoved` is 0 for a blank, zero, negative, fractional, equal, or higher quantity; `detailsChanged` for each member, for a changed print, and for quantity alone
- [x] 4.2 Rename `CollectionDeleteDialog.vue` to `CollectionConfirmDialog.vue` with the props of Decision 2; `CollectionListView.vue` uses it. The existing delete tests pass unchanged
- [x] 4.3 `src/app/collectionEdits.test.ts`, new, failing first, then `CollectionFormView.vue` and `CollectionCardForm.vue` (the hint). Cases: every "Collection Edit Confirmation" scenario; Enter in a field asks too; a changed print with a lower quantity says the kept copies take the form's details; a count or condition refetched after the form opened is the one used; a refetch with the dialog open updates its text, or closes it when nothing would be removed; the notice names the count removed although the refetch has finished; confirming sends one request with today's body; a conflict after confirming shows in the form's summary with the values kept; the entry is read before every edit save, so a lost answer after a merge, a retry after a conflict, a change in a window beside this one, and a save during a refetch all ask; a failed read sends nothing and keeps the values; leaving the page during the read sends nothing
- [x] 4.4 Evidence: `pnpm run frontend:check` passes

## 5. Return To The List

Review tier: T2: it moves focus after navigation.

- [x] 5.1 `src/features/collection/listReturn.test.ts`, new, failing first, then `listReturn.ts`. Cases: another owner or card gets the plain list; a taken visit is forgotten; a visit with no mark, or with an earlier visit's mark, returns nothing and is forgotten; a change of signed-in user forgets it; a row is found by id, then by the eight identity fields, else not at all
- [x] 5.2 `src/app/collectionEdits.test.ts`, failing first, then `CollectionListView.vue` (remember on the name link and Edit, focus on return), `CollectionFormView.vue` (save and Cancel), `CollectionDetailView.vue` (Back To Collection), and `CollectionProblem.vue` (`backTo`). Cases: every "Return To The Collection List" scenario; text typed but not yet in the address is kept; a card page for a card that no longer exists has the same way back in both its links; focus moved during the refetch is not taken back; the pack context's cancel and the `return_to=show` path are unchanged; an edit that went through the catalog to change its print returns to the list
- [x] 5.3 Evidence: `pnpm run frontend:check` passes; record the collection budget group's figure

## 6. Browser Journeys And Documents

Review tier: T1.

- [x] 6.1 `e2e/collection-edits.e2e.ts`, new, with a fresh user on the `accounts` server, as `collection-journeys.e2e.ts` does. Journeys: three copies, Quantity 1 and Condition Damaged, Escape, save again, Remove 2 Copies, the notice, and one Damaged copy left; two entries combined by a condition change, with the notice; a searched and value-sorted list long enough to scroll, edited, saved, and cancelled, with the row focused and in view each time; the same by way of the card page
- [x] 6.2 `e2e/accessibility-matrix.e2e.ts`: a row for the edit confirmation open, with the focus checks its delete row makes
- [x] 6.3 `docs/architecture.md`: Collection Routes (`different_cards`, the return, the confirmation), the Collection rules list, and the analytics Browser app paragraph's strings. `docs/design/design-system.md`: the count and list of dialogs, and any sentence the copy changes make untrue
- [x] 6.4 Evidence: the changed journeys pass in a `pnpm validate` run

## 7. Review And Acceptance

- [x] 7.1 Independent review of the whole change at T2 until no material findings remain, recorded in the Review Record
- [x] 7.1a Fix round 1's findings, each with a test that fails first: typed values kept and the summary shown when the print changed elsewhere; the form's subtitle only when the form shows; the dialog's question announced when it changes while open; the "applies to all copies" hint in Quantity's description; `useReadCollectionItem` writes no cache entry once the user's state is dropped; an edit answered after the signed-in user changed shows no notice and records nothing
- [x] 7.2 With `main` merged in, `pnpm validate`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate safe-collection-edits --strict`, and `git diff --check` pass; record each
- [x] 7.3 On the `grimoire-validate` stack, repeat the review's test by hand: three Lightning Bolts, Quantity 1, Condition Damaged. The dialog asks, Keep Editing loses nothing, and nothing was sent
- [x] 7.4 With the owner's OK, merge into `main` and archive with spec sync
