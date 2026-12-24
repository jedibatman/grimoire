## Context

One database row is one physical copy. The list shows copies that share game, name, set code, collector number, print, finish, condition, and notes as one row, which the code calls a group. Facts below were read from the code at `37002794`.

- **An edit covers the whole group.** `CollectionFormView.vue` sends `PATCH /app-api/collection/cards/{id}` with the full form. The server resizes the group to the sent quantity, writes the new details to every copy it keeps, and deletes the rest ("Atomic Partial Group Mutation", "Deterministic Representative Copy And Group Resizing"). That contract is right for a client that asks for it; the form is what fails to say so.
- **The answer shows a merge.** An update returns the resulting group under the addressed copy's id, including copies that already had the new identity. So an answered `copy_count` above the quantity sent means a merge.
- **An edit loses the list.** After a save or Cancel, `CollectionFormView.vue` goes to `{ name: 'collection' }` with no query, unless `return_to=show`. The card page's Back To Collection does the same.
- **`unique_cards` counts groups.** The list uses it for the "{n} of {total}" status line and to know whether the collection is empty, and shows it as "Unique cards". Only the browser list carries the statistics; `/api/v1/cards` does not.
- **The numbers.** Read-only queries on 12/24/2026: 11,718 copies, 5,552 groups, 3,958 different cards. Counting by Oracle card and by game and name gives the same 3,958, and no copy lacks a print.
- **Focus and scroll on navigation.** The router focuses the new page's `h1` in a `nextTick` after each path change and scrolls a pushed page to the top.

## Goals / Non-Goals

**Goals:** no copy is removed from the edit form without a question; the owner gets back to the same list and card; "different cards" is true; the collection's words are a collector's.

**Non-Goals:** the proposal's Not In Scope list. In particular, no per-copy editing: the count editor replaces this form's quantity handling later, so nothing here adds structure for it.

## Global Constraints

### Counts

| Name | Value |
| --- | --- |
| New member of `CollectionStatsRepresentation` | `different_cards`, `int32`, required, directly after `unique_cards` |
| Key of a group with a known print | its Oracle card id |
| Key of any other group | game and name, name lower-cased by the invariant culture |
| Number format | `Intl.NumberFormat('en-US')`, through `formatCount(value: number): string` in `src/frontend/src/shared/numbers.ts` |

### Edit Form Strings

`{n}` is the item query's current copy count for the entry, `{q}` the quantity sent, `{r}` is `{n}` minus `{q}`. Counts go through `copyCount` or `formatCount`. "Other details changed" means `detailsChanged` (Interfaces, group 4): the request differs from the item query's current card in anything but the quantity. It does not compare with the values the form opened with, which a refetch or a changed print leaves behind.

| Where | Text |
| --- | --- |
| Hint above the fields, `{n}` above 1 | `Changes here apply to all {n} copies.` |
| Dialog question | `Remove {r} of {n} copies of {name}?` |
| Dialog detail, only the quantity changed, `{q}` is 1 | `1 copy stays as it is. This cannot be undone.` |
| The same, `{q}` above 1 | `{q} copies stay as they are. This cannot be undone.` |
| Dialog detail, other details changed too, `{q}` is 1 | `1 copy stays, with the details on this form.` then the removed sentence |
| The same, `{q}` above 1 | `{q} copies stay, with the details on this form.` then the removed sentence |
| Removed sentence, `{r}` is 1 | `The other 1 is removed, not kept as it was. This cannot be undone.` |
| Removed sentence, `{r}` above 1 | `The other {r} are removed, not kept as they were. This cannot be undone.` |
| Confirming button | `Remove 1 Copy` or `Remove {r} Copies` |
| Other button | `Keep Editing` |
| Notice, neither removed nor combined | `Card updated successfully.` (unchanged) |
| Notice, removed | `Updated {name} and removed {r copies}.` |
| Notice, combined with `{m}` = answered count minus `{q}` | `Updated {name}. Combined with {m} matching {copy/copies} you already had, for {total} copies in all.` |
| Notice, both | `Updated {name} and removed {r copies}. Combined with {m} matching {copy/copies} you already had, for {total} copies in all.` |
| Form summary, the entry's printing changed elsewhere | `This card's printing changed in another window, so nothing was saved. Check the form, then save again.` |

`{name}` in the question is the entry's stored name; in the notice it is the answered name. `{r}` in the notice is worked out before the request is sent, because the refetch that follows a save changes the item query's count.

### Copy Changes

| File | Today | New |
| --- | --- | --- |
| `CollectionListView.vue` lede | Manage your personal card inventory with internal ownership and API-backed automation. | Every card you own, with its condition, notes, and value. |
| list heading | Grouped Collection | Your Cards |
| hint under it | Default order stays anchored on card identity, … | removed |
| status line | Showing {n} group(s), … / {n} of {total} group matches, groups match … / No groups match … | Showing {n} entry/entries, … / {n} of {total} entry matches, entries match … / No entries match … |
| third tile | Unique cards; Grouped rows split by print, finish, condition, and notes. | Different cards, showing `different_cards`; Each card counted once, whatever its printing, finish, or condition. |
| second tile caption | All physical copies saved right now. | Every copy you own. |
| Manual add tile | Capture a fallback record. / Use the manual form for non-MTG entries or unsupported catalog cases. | Type the details yourself. / For other games, or a card the catalog does not have. |
| row and card page source | Catalog, Manual / Catalog-backed, Manual | nothing for a catalog print; Manual otherwise. The card page's Source row shows only with Manual |
| `CollectionDeleteDialog.vue` detail | Every copy in this group is removed. This cannot be undone. | Every copy in this entry is removed. This cannot be undone. |
| `CollectionDetailView.vue` lede | {game} entry owned by your internal Grimoire account. | removed; Game is already a row below |
| card page rows | Catalog print ID, Record ID | removed |
| `presentation.ts` `valueCaption`, nothing priced | No priced groups yet. Add catalog-backed cards with finish and price data to build a collection value. | No prices yet. Add cards from the catalog, with a finish, to see what your collection is worth. |
| `entryContextCopy.pack` | This stays in the same print-selection flow: … | Pick the set you opened, choose the print, then fill in the details here. |
| `entryContextCopy.single_card` | This is the direct one-card flow: … | Find the card in the catalog, choose the print, then fill in the details here. |
| `entryContextCopy.manual` | Use the manual form for fallback records and non-MTG entries … | For other games, or a card the catalog does not have. |
| `formSubtitle`, pack | Pack add keeps the exact print locked while you capture … | With a print: The print is set. Fill in quantity, finish, condition, and notes. Without one, the "otherwise" text below |
| `formSubtitle`, single card | Single-card add keeps the exact print locked … | The same text as pack |
| `formSubtitle`, has a print | The print identity is derived from the local MTG catalog. … | The card and printing come from the catalog. You can change everything else here. |
| `formSubtitle`, editing with no print | Manual entries remain available for unsupported games and fallback records. | You added this card by hand, so you can change all of its details. |
| `formSubtitle`, otherwise | Use the MTG catalog for Magic cards, or capture a manual fallback entry for other games. | Use the catalog for Magic cards, and this form for other games. |
| `CollectionFormView.vue` eyebrow | Collection entry context | Adding Cards |
| `CollectionCardForm.vue` manual note | Magic entries now require selecting a catalog print first. … | Magic cards are added from the catalog. Use this form for other games. |
| `CatalogListContext.vue` eyebrow | Acquisition context | Adding Cards |
| `ManaBoxImportPreview.vue` total | Groups | Entries |
| `importedMessage` | … into {n} group(s) … | … into {n} entry/entries … |
| `CatalogListView.vue` count | {n} Oracle-card match(es) | {n} card(s), with commas |
| `CatalogListView.vue`, no match | No Oracle cards matched that search. Adjust the text or filters. | No cards matched that search. Adjust the text or filters. |
| `SignedInHome.vue` | Unique Cards | Different Cards, showing `different_cards` |
| Analytics route title and `h1` | Premium Analytics | Analytics |
| Analytics lede | Snapshot-backed collection history, … for entitled accounts. | How your collection's value changes from day to day. |
| Analytics loading, loaded | Loading premium analytics… / Premium analytics loaded. … | Loading analytics… / Analytics loaded. … |
| Load failure notice | Premium analytics could not be loaded right now. Please try again from your collection page. | Analytics could not be loaded right now. Try again from your collection page. |
| Denial notice (`shared/session.ts`) | Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access. | Analytics is not enabled for your account yet. Ask an administrator to turn it on. |
| Snapshot Window tile | Showing the most recent persisted daily snapshots. | The most recent days with a saved value. |
| Pricing Coverage tile | Priced groups in the latest snapshot. | Entries with a price in the latest snapshot. |
| `latestSnapshotCopy`, nothing priced | No priced groups were captured in that snapshot. | Nothing in that snapshot had a price. |
| `statusCopy` captured, deduplicated, present | Today was missing, … / Today already existed, … / A current-day snapshot was already available … | Today's value was saved when you opened this page. / Today's value was already saved, and was updated just now. / Today's value was already saved. |
| History lede, column | Bounded server-side history from persisted daily collection snapshots. / Unique cards | Your collection's value on each saved day. / Entries |
| Movers, losers ledes | Biggest priced gains across … / Biggest priced drops without fabricating deltas … | Biggest gains between the latest two snapshots. / Biggest drops between the latest two snapshots. |
| Collection's analytics panel title, messages | Premium analytics; Your account can open the premium analytics dashboard right now.; Analytics access is granted manually per account. … the paid analytics surface. | Analytics; See how your collection's value changes from day to day.; Analytics is not enabled for your account. Ask an administrator to turn it on. |

Every other string stays, "Open analytics", "Locked for this account", and the panel's lead line included. Counts that change to `formatCount`: the three collection tiles' two counts, the status line, `copyCount`, `rows`, `deleteQuestion`, the card page's Copies, Home's two counts, the ManaBox preview's totals and its rows' Copies column, `importedMessage`, the catalog's match count, and the analytics Snapshot Window, Pricing Coverage, and history counts. Every count and row or change number in `importExportPresentation.ts` uses it too, in place of `String(…)` and the file's own `Intl.NumberFormat`; only a copy's position in a file (`copy 3:`) stays plain. So do the owned counts in `OwnedCount.vue`, the owned and added counts in `CollectionQuickAddView.vue`, and the owned count in `CatalogPrintOwnership.vue`'s notice, visible and spoken.

## Decisions

### Decision 1: Ask in the browser, and leave the update contract alone (12/24/2026)

The form knows the entry's copy count and asks when the quantity to send is a whole number from 1 up to one less than that count. Every edit save first reads the entry again, and decides from that answer. TanStack Query refetches when a tab becomes visible, not when a window beside another regains focus, and a save whose answer was lost, or that met a conflict, leaves the last count stale. Without the read, a retry could remove merged copies unasked (found in group 4's review). When the read fails, nothing is sent and the form shows the message a save with no answer shows today; when the entry is gone or the collection is unavailable, the form shows that problem state, as a save does today. When the page, card, or print changed during the read, nothing is sent. A print the owner chose in the catalog stands, and is sent. Otherwise, when only the print changed, the form takes the new print and keeps each of quantity, condition, and notes that the owner had changed, and a changed finish when the new print offers it; the summary says that nothing was saved, and why. The open dialog reads the same live values, and closes without sending if a refetch leaves nothing to remove. Any other quantity goes to the server as today, which answers a field error.

Rejected: a server refusal unless the request says it means to remove copies. It would change a contract the public API and the iPhone's rules share, to guard a form that is being replaced. The remaining gap, copies added in another window between that read and the save, is accepted.

### Decision 2: One confirm dialog component (12/24/2026)

`CollectionDeleteDialog.vue` becomes `CollectionConfirmDialog.vue` with `question`, `detail`, `confirmLabel`, `cancelLabel` (default `Cancel`), `message`, and `busy`, keeping its focus behavior. The delete confirmation and the edit confirmation both use it. The edit form closes the dialog before it sends, so a failed save shows in the form's own error summary.

### Decision 3: Hold the place in memory, tied to one card (12/24/2026)

A module, `features/collection/listReturn.ts`, remembers one visit: the owner, the list's query, and the card whose name link or Edit was followed. The form and the card page ask it for the way back and get the plain list unless owner and card match. The returned location carries `collectionReturn` in history state, holding the visit's own key. The list acts only when that key matches the remembered visit; otherwise it forgets the visit. The key matters because the mark stays on its history entry: after a second visit, browser Back reaches a marked entry whose key no longer matches. A click that opens another tab remembers nothing, since this tab never left the list. The visit is also forgotten when the signed-in user changes, through `onUserStateDropped` in `src/frontend/src/shared/session.ts`.

Rejected: putting the search in the edit page's address, which would have to survive the catalog's re-identification detour and the card page as well; and `router.back()`, which goes to the wrong page after that detour.

### Decision 4: Focus the card's link after the router has finished (12/24/2026)

On a return, the list waits until its data is loaded and no refetch is running, then, in a `setTimeout` of 0 so the router's own focus and scroll come first, looks for the row by id and then by the eight identity fields. It acts only while focus is on the page body or the page heading, with `focus({ preventScroll: true, focusVisible: true })`, so the ring shows after a mouse click too, and `scrollIntoView({ block: 'center' })`. It does this once per visit, and not at all once the owner has changed the search or order. A saved edit answered after the owner left its form shows its notice and does not navigate, because that would replace the page they chose.

### Decision 5: Add `different_cards`, keep `unique_cards` (12/24/2026)

The status line and the empty state need the number of rows, and analytics stores the same number under the same name. Redefining `unique_cards` would break all three. `CollectionAggregates`, which analytics reads, does not change: the browser list computes the new count beside it from groups it already holds, with no extra query.

### Decision 6: The word is "entry" (12/24/2026)

The owner asked for "one entry per printing" in the next piece. Using the word now means only what an entry holds changes later, not what it is called. The code keeps "group" internally; renaming identifiers would touch far more than the owner sees.

### Decision 7: Build now, beside the paused `deck-builder-loop` (12/24/2026)

`deck-builder-loop` holds a `building` claim, but the owner paused it on 12/9/2026 after its group 3, with no date to resume. Waiting for it would hold this change with no end.

The two claims do not conflict: neither owns a path the other declares, and they touch no requirement of the same name. They share ten files, counting two generated contracts. On `change/deck-builder-loop/a` only the two contracts have changed, and those are regenerated, never merged by hand. The other eight are untouched there.

[Parallel Changes](../../../docs/development/parallel-changes.md#split-on-second-touch) would have this change first split the shared files it lists, here `catalog.test.ts`, `collection.test.ts`, `collectionLookup.test.ts`, and `collectionFixtures.ts`. This change does not split them. The rule keeps two branches from editing one file at once, and only one branch is moving. When `deck-builder-loop` resumes, it must merge `main` before its group 4, so that it edits these files with this change already in them. Its plan does not say so yet; task 1.4 adds that step. If it resumes before this change merges, whichever change next needs one of the four splits it first.

New tests go in this change's own files, `collectionEdits.test.ts` and `collection-edits.e2e.ts`, where they do not simply replace an old string.

### Decision 8: One build branch, four groups in order (12/24/2026)

`change/safe-collection-edits/a`, groups 2 to 6 in order. They overlap in `CollectionListView.vue` and `CollectionFormView.vue`, so they are not built side by side.

## Interfaces

**Group 2 produces**

- `CollectionDifferentCardsProductRule.Count(IEnumerable<(Guid? OracleCardId, string Game, string Name)> groups): int`
- `CollectionSummaries.Stats(CollectionAggregates aggregates, int differentCards, string displayLocale)`
- `CollectionStats.different_cards: number` in the generated frontend types

**Group 3 produces**

- `formatCount(value: number): string`
- `entryCount(count: number): string` in `presentation.ts`: "1 entry", "5,552 entries"
- `sourceLabel(card): 'Manual' | null`

**Group 4 produces**

- `CollectionConfirmDialog.vue` (Decision 2)
- In `presentation.ts`: `removeQuestion(name: string, copyCount: number, removed: number): string`, `removeDetail(kept: number, removed: number, detailsChanged: boolean): string`, `removeLabel(removed: number): string`, and `savedMessage(saved: CollectionCardSummary, sentQuantity: number, removed: number): string`
- `detailsChanged(body: CollectionCardWrite, card: CollectionCardSummary): boolean` in `formState.ts`: true when any member of `body` other than `quantity` differs from the same member of `card`
- `copiesRemoved(quantity: CollectionCardWrite['quantity'], copyCount: number): number` in `formState.ts`: 0 unless the quantity is a whole number from 1 to `copyCount - 1`

**Group 5 produces**, in `listReturn.ts`

- `rememberListVisit(owner: string, query: LocationQueryRaw, card: CollectionCardSummary): void`: starts a visit with a new key, `Date.now()` and a counter joined as text, so a reload cannot repeat one
- `rememberSavedCard(owner: string, saved: CollectionCardSummary): void`: replaces the remembered card's details when the owner and id match
- `listReturn(owner: string, cardId: string): RouteLocationRaw`
- `takeListReturn(owner: string, mark: unknown): CollectionCardSummary | null`: the card when `mark`, the history state's `collectionReturn`, is the visit's key and the owner matches, else `null`; forgets the visit either way
- `CollectionProblem.vue` gains `backTo: RouteLocationRaw`, default `{ name: 'collection' }`; the form and the card page pass `listReturn(…)`, so every Back To Collection on a page goes to the same place
- `findReturnedRow(cards: readonly CollectionCardSummary[], card: CollectionCardSummary): CollectionCardSummary | null`

## Review Focus

- No path from the edit form removes a copy without the dialog, including Enter in a field, a changed print, and an entry whose count changed after the form opened.
- The dialog's sentence is true in every case: what stays, what changes, what goes.
- Focus on return never fights the router, the delete flow's focus recovery, or a reader who has moved on.
- `grimoire-public.json` is unchanged, and analytics reads the same aggregates as before.
- Every MODIFIED requirement equals the main spec's text apart from the intended edits.

## Assumptions

- A print-less MTG group would count apart from the same card with a print. The owner has none, and such a group is sent to re-identification when edited.
- The specifications keep the word "group" for what the owner sees as an entry, as the code does (Decision 6).
- Later pieces will rewrite parts of these pages. The strings here are meant to be right today, not final.

## Risks / Trade-offs

- **A long list moves after it paints.** A cached list shows at the top, then jumps to the card when the refetch ends (86 ms for the server's part, measured on the owner's collection). Accepted over focusing a row that the refetch may move.
- **Back, then Forward to a form, then Cancel, opens the plain list.** Going Back to the list ended the visit. Accepted: nothing is lost but the place.
- **Copies added in another window at the moment of a save** make the notice call them already owned, which they are.
- **The catalog's filters dialog still says "Oracle cards".** `CatalogFiltersDialog.vue` is outside this change's write set; the later catalog search piece rewrites that dialog.
- **A click counts as leaving only once its page opens.** A save answered while a slow page is still loading can override that click, and Cancel pressed while a save is reading the entry does not stop the save. Neither removes copies unasked. Accepted.
- **An edit that fails after the owner left its form says nothing.** So it was before this change; the edit is not saved, and no copies are lost. Deferred.
- **`docs/operations/operations.md` quotes the old "Premium analytics" message.** The file is outside this change's write set; the sentence was corrected on `main` right after the merge (`7699299f`).
- **An entry that loses its print in another window sends its open form to the catalog to choose one,** as before, and what was typed is lost. Accepted: the form cannot be saved without a print.
- **On a phone, two stacked notices can cover the Cancel button at the end of the next form** until one leaves or is dismissed. So it was before this change. Deferred.
- **An open dialog can close without a reason shown,** when the form's address names the entry's old print, that print is not cached, and a refetch brings a new one. Nothing is sent and what was typed stays. Accepted.
- **A delete answered after the signed-in user changed still names the card to the next user.** So it was before this change. Deferred.
- **Many tests pin the old words.** They change with the strings, in the same group, and no assertion is dropped.

## Owner Approval

The Repository Owner approved this plan on 12/24/2026 and chose to build it now. The approval covers building before `deck-builder-loop` archives, not splitting the shared test files, and adding the merge step to that change's plan (Decision 7). Merging the finished work into `main`, archiving, and any push each need a new approval.

The owner approved the merge into local `main` and the archive on 12/24/2026; the merge is `4462ecc1`. On the branch at `66c604aa`, with that `main` merged in, `pnpm validate` passed in 10m39s: browser suite 1,021 passed, 13 skipped by viewport; frontend 2,570 of 2,570; .NET integration 5,913, server 461, and game rules 1,710 passed, none failed, 12 explicit tests not run. A push still needs its own approval.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1, 12/24/2026 | Independent plan reviewer (subagent) | 4: "details changed" was undefined, so the dialog could say something false after a refetch; the return mark outlived its visit; "plain list" contradicted searched links and Back; the comma rule and the design disagreed | All fixed, with cases added to tasks 3.2, 4.1, 4.3, 5.1, and 5.2. 7 minor points: 6 fixed, and Back-then-Forward recorded as an accepted risk |
| 2, 12/24/2026 | The same reviewer | None. No further material findings | 1 minor: two more counts named in the comma rule, with a case in task 3.3 |
| 3, 12/24/2026 | The same reviewer, on the change from waiting to building now | 1: Decision 7 stated as fact a merge that `deck-builder-loop`'s plan does not hold | Decision 7 says it must, task 1.4 adds the step to that plan, and task 1.3 names both choices for the owner |
| Whole change, round 1, 12/24/2026, `c5ecc435..b74b22cb`, T2 | Four independent reviewers | 2. Save erased typed values without a word when another window had changed the entry's print (4 of 4, each with a probe). The edit page called a catalog card "added by hand" while it loaded and on its problem pages (2 of 4, with probes). None found a way to remove copies unasked | Task 7.1a, with 4 minor: a changed count announced in the open dialog; the hint tied to Quantity; the read answered after sign-out kept out of the cache; no notice to the next user about the last one's card |
| Whole change, round 2, 12/24/2026, `b74b22cb..dc5e3609` | One of the four | None. No further material findings | 4 minor: the print the owner chose in the catalog, now in the spec, Decision 1, and the architecture guide; a dialog that can close without a reason and a delete's late notice, both in Risks; one comment rewrapped |

## Build Record

| Group | Built | Evidence | Review |
| --- | --- | --- | --- |
| 2 | 12/24/2026, `4b340cee` | Integration tests for Collection, OpenApi, and Analytics 1,684 of 1,684; `Grimoire.Server.Tests` 461 of 461 in Release; `frontend:check` passes. In Debug, `GameRulesReferenceBoundaryTests.SignatureRuleReportsExactlyTheProbeViolations` fails, as it does on `main` | T1, no material findings. 2 minor: Release named in task 2.4, and fixtures that report more different cards than entries, fixed in group 3 |
| 3 | 12/24/2026, `b4dfb81a`, `98a485b9`, `fcead7ed`, `85dd5dbe`, `24a7d5f6` | `frontend:check` passes, 2,451 of 2,451 tests. The changed browser journeys pass typecheck and lint only; they run in group 6. Search for 3.7: every template text, text attribute, and string literal in `src/features/` `collection`, `home`, `analytics`, and `catalog`, and in `src/shared/`, 0 uses of a word "Plain Collection Wording" bans and 0 of "group" as a word shown on the four pages. Every count of copies, cards, entries, and rows there goes through `formatCount`, except the catalog status line's cards on one page, which cannot reach 1,000. Left as they are, because no table lists them: "Oracle cards" and "Oracle metadata" in the catalog list's filters dialog, and the plain count in the catalog detail page's "You now own {n}." notice | T1, no material findings. 2 minor: the "You now own {n}." notice takes `formatCount`, fixed in group 4; the filters dialog is deferred (Risks) |
| 4 | 12/24/2026, `e1c12235`, `221c00b8`, `0c2530c4`, `01dc71dd`, and `42098f14` for the review's two findings | `frontend:check` passes, 2,499 of 2,499 tests, twice in a row; collection budget group 44,104 of 61,440 bytes. Both findings were reproduced by failing tests first: a retry after a lost answer or a conflict, and a change in a window beside this one, with a real `focus` event and with none. An earlier full run failed one Quick Add test, "marks a log row after an Undo that answers missing", in code this group does not change; it passed in every run since. No browser journey has run: jsdom has no modal dialogs, so Escape and the focus return are proven in a real browser in group 6. Beyond the tables: a saved form, new or edited, stays busy until the page changes, so a second press cannot save again; an edit's notice stays an edit's notice when the owner leaves the form before the answer; and the dialog's detail is its accessible description, for the delete too. The confirming button sends without a second read, so a change made elsewhere while the dialog is open is part of the gap Decision 1 accepts | T2. Round 1: 2 material, both a stale count that let a retry or a save beside another window remove copies unasked; fixed in `42098f14` by reading the entry before every edit save. Round 2: no further material findings. 3 minor: focus return after the read, fixed in group 5; the unavailable collection, now in the spec; test coverage, optional |
| 5 | 12/24/2026, `40f46a00`, `7490c373` for group 4's focus finding, `8bc204a9`, and `825e81b3` for the review's two minor bugs | `frontend:check` passes, 2,552 of 2,552 tests; collection budget group 44,947 of 61,440 bytes. Both bugs were reproduced by failing tests first. Taking out each rule in turn (the click that opens another tab, the wait for the refetch, the `setTimeout`, focus already moved, a new search or order, the saved details, the late answer) failed at least one test. No browser journey has run: jsdom neither scrolls nor draws a focus ring, so both are proven in a real browser in group 6. Beyond the decisions: the focus call also passes `focusVisible: true`, so the ring shows after a mouse click too; a change of search or order before the refetch ends drops the return; and an edit answered after the owner left the form no longer navigates, because that would replace the list Cancel had returned them to. A new card's late answer still opens the collection, as before | T2, no material findings. 3 minor: a late answer after moving straight to another entry's form, and typed search text canceling a click on an entry, both fixed before group 6; a click counts as leaving only once its page opens, accepted (Risks) |
| 6 | 12/24/2026, `5296c61f`, `75625e6f`, and `b780657f` | `pnpm validate` passes at `b780657f` in 10m37s: browser suite 1,021 passed, 0 failed, 0 flaky, and 13 skipped, each a test for one viewport only; `Grimoire.Server.IntegrationTests` 5,913 passed, `Grimoire.Server.Tests` 461, `Grimoire.GameRules.Tests` 1,710, none failed. The five journeys in `collection-edits.e2e.ts` and the edit confirmation's step in the accessibility matrix pass at both viewports. They found no product bug. Taking out the list's scroll, its `focusVisible`, or the dialog's own focus call, or sending while the dialog is open, each failed the journeys that cover it. Beyond the tasks: one journey for browser Back and for the Collection link, whose scroll position only a real browser can show. A search of `docs/` and `README.md` for the strings Copy Changes removed finds one left: `docs/operations/operations.md` still quotes the old analytics load failure notice. That file is outside this change's write set, so it is not fixed here. Two gaps the design guide listed changed with them: the analytics denials no longer say "operator", and most counts share one formatter | T1. 1 material, in a test: the Back and Collection link journey finished checking before the list's refetch, so it passed with the visit key ignored. It now waits for the fresh answer and leaves the entry off-center; both halves fail with the key ignored, at both viewports. 2 minor, fixed: a comment that named the wrong covered control, and the pack context's Cancel in the architecture guide |
| 7.1a | 12/24/2026, `f65202e4` | Each finding has a test that failed first, 18 failing cases in all. `frontend:check` passes, 2,570 of 2,570 tests, twice in a row; collection budget group 45,331 of 61,440 bytes. The browser journeys were not run again; none of their locators or strings changes. When a refetch brings a new print while the dialog is open, the summary says so too, because that save was stopped; a refetch with no save pressed says nothing. A print the owner chooses in the catalog still starts the form afresh, and what was typed before is not carried over, as before. The check for another signed-in user covers a new card's notice as well as an edit's | Review Record, whole change, round 2 |
| 7.2 | 12/24/2026, at `d034ae70`, which holds all of `main` | `pnpm validate` passes in 10m57s: browser suite 1,021 passed, 0 failed, 0 flaky, 13 skipped by viewport; frontend 2,570 of 2,570; .NET integration 5,913, server 461, and game rules 1,710 passed, 12 explicit tests not run. `check:naming`, `check:write-set`, `check:openspec`, `check:docs`, strict validate, and `git diff --check` pass | Not needed |
| 7.3 | 12/24/2026, `grimoire-validate` stack | By hand, three Lightning Bolts, Quantity 1, Condition Damaged: Enter asked "Remove 2 of 3 copies of Lightning Bolt?"; Escape sent nothing and kept every value, with focus back on Quantity; Remove 2 Copies sent one request, and the searched, value-sorted list came back with focus on Lightning Bolt and the notice "Updated Lightning Bolt and removed 2 copies." | Not needed |
