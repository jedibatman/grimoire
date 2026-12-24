Status: drafted and reviewed 12/24/2026; approved by the owner 12/24/2026.

Rules for every group:
- Every string, name, and number is in the design's Global Constraints and Interfaces. An implementer who finds the code differs from the design's Context, or needs a string the tables do not list, stops and reports it.
- Write the failing test first in every task that names one. A test that pins the old page moves to the new one; an assertion is dropped only when what it checks is gone, and the group's evidence lists each.
- Frontend paths are under `src/frontend/`, backend paths under `src/backend/Grimoire.Server/Features/`, and backend test paths under `tests/Grimoire.Server.IntegrationTests/`, unless they start with `docs/`.
- No new dependency and no new style token.
- Never touch the `grimoire-app` Compose project. One validate-profile stack command at a time.
- Before each commit, run `pnpm check:naming`. Commit code, evidence, and ticked tasks together, unsigned.
- Every group from 3 on ends with `pnpm run frontend:check` passing, and every group has one independent review before the next starts.

Review tiers: group 2 T1; group 3 T2; group 4 T1; group 5 T2; group 6 T1; group 7 T2; group 8 T1; the whole change T2.

## 1. Plan Approval

- [x] 1.1 `pnpm exec openspec validate collection-in-pictures --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check` pass
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record
- [x] 1.3 The Repository Owner approves the plan and makes the two choices (design, Decisions 5 and 6); record both with the date, and change the specs and tasks if a choice differs from the draft
- [ ] 1.4 Land this change on `main` as `planned`. Check that `change/deck-builder-loop/a` still changes none of the shared files except the generated contracts. Then set `building`, claim with `pnpm change:claim collection-in-pictures`, and cut `change/collection-in-pictures/a`

## 2. Catalog Contract

Review tier: T1.

- [ ] 2.1 `Catalog/CollectionSupport/CollectionCatalogListPrintsPostgreSqlTests.cs`, new, failing first, then `Catalog/Contracts/CollectionCatalogListPrints.cs` and its implementation and registration in `Catalog/Internal/CollectionSupport/`. Cases: a print with every field, one with no picture and no rarity, an unknown print, an empty request that runs no query, and one query for 5,000 prints
- [ ] 2.2 The same file, failing first, then `FilterOracleCardsAsync` with the fragments of `Catalog/Internal/Persistence/CatalogSearchSql.cs`. Cases: one color, two colors, `C` alone, `C` with another, one type, two types, colors with types, neither, which runs no query, and a value with U+0000 or a lone surrogate, which fits nothing; and, for each case, the same Oracle cards as the catalog list's search over the cards that list can show, plus a memorabilia card that only the contract answers
- [ ] 2.3 Evidence: the integration tests of the `Catalog` namespace pass, with `CatalogReadSqlShapeTests` unchanged

## 3. Entries, Filters, And Other Copies

Review tier: T2: every number on the page comes from here. Consumes group 2.

- [ ] 3.1 `Collection/CollectionEntryRuleTests.cs`, new, failing first, then `Collection/Internal/Rules/CollectionEntryProductRule.cs`. Cases: every "Collection List Entries" scenario; the lead group and lead printing with each tie; value order with unpriced entries last; name order; distinct notes; an entry's counts equal the sum of its groups
- [ ] 3.2 `Collection/CollectionListParameterBinderTests.cs`, new, failing first, then `Collection/Internal/Http/CollectionListParameterBinder.cs`. Cases: both key forms, repeats, blanks, trimming, unknown `by`, 100 and 101 values, 64 and 65 code points, and `sort` and `q` as today
- [ ] 3.3 `Collection/CollectionListEntriesPostgreSqlTests.cs`, new, failing first, then `Collection/Internal/Reading/` (`ICollectionBrowserReads`), `Collection/Internal/CollectionModule.cs`, and `Collection/Internal/Http/CollectionEndpoints.cs`. `Collection/Backup/CollectionBackupDatabase.cs` constructs the read service; change it only if the constructor changes. Cases: every "Collection List Filters" scenario; the entries of an unfiltered list add up to `meta.stats`; `meta.stats`, `meta.sets`, and `total_entries` cover the whole collection under a filter; another owner's copies appear nowhere; the gate runs before any filter is read; colors and types run no catalog query unless one is asked for
- [ ] 3.4 The same file, failing first, then the item route's `print` members and `other_groups`, with the new statement in `Collection/Internal/Persistence/CollectionSql.cs`. Cases: both "Collection Card With Its Other Copies" scenarios, a manual card, a card with no other group, and one statement for the other groups however many the collection holds
- [ ] 3.5 Update the recorded answers in `Collection/CollectionReadPostgreSqlTests.cs`, `CollectionLookupPostgreSqlTests.cs`, `CollectionRoundTripSuite.cs`, `CollectionTransportDoubles.cs`, `CollectionTransportOutcomeTests.cs`, `CollectionLookupTransportTests.cs`, `CollectionTransportTestHost.cs`, `CollectionTransportWorld.cs`, and `CollectionContractTests.cs`; show that the public transport's are unchanged. The in-memory services record browser list and item calls, and `TheEndpointsPassTheAuthenticatedOwnerAndTheRequest` checks the owner on both, since the PostgreSQL world records only `ICollectionReadService`
- [ ] 3.6 Run `pnpm contract:regenerate`; show that `grimoire-public.json` is unchanged. Adapt `src/api/collection.ts` and its test, the fixtures, and today's list page to the new answer, so that the website works at this commit: rows show entries, and Delete moves from the rows to the card page with its confirmation and today's return to the plain list. The delete cases of `src/app/collection.test.ts`, `collectionEdits.test.ts`, `collectionList.test.ts`, and `collectionExportNotice.test.ts` move with it
- [ ] 3.7 Evidence: the integration tests of the `Collection`, `Catalog`, `OpenApi`, and `Analytics` namespaces, `dotnet test --project tests/Grimoire.Server.Tests -c Release`, and `pnpm run frontend:check` pass

## 4. The Remembered View And The Address

Review tier: T1. Consumes group 3.

- [ ] 4.1 `src/shared/collectionView.test.ts`, new, failing first, then `collectionView.ts`. Cases: the four combinations, the default removing the entry, an unknown value, and storage that throws
- [ ] 4.2 `src/shared/collectionUrlContext.test.ts`, failing first, then the five filters in `collectionUrlContext.ts`. Cases: case, repeats, blanks, unknown colors and finishes, both key forms, and `q` and `sort` kept
- [ ] 4.3 `src/shared/ownerQueries.test.ts` and `src/app/home.test.ts`, failing first, then `ownerQueries.ts` and `src/features/home/SignedInHome.vue`. Cases: the same key for the same request in any order; Home asks for the remembered unit
- [ ] 4.4 `e2e/support/fixtures.ts`: `expectStorageAllowlist` takes the new entry with its three values, and `allowedSearchParameters` takes `finishes[]`
- [ ] 4.5 Evidence: `pnpm run frontend:check` passes

## 5. The Picture Grid

Review tier: T2. Consumes groups 3 and 4.

- [ ] 5.1 `src/features/collection/entries.test.ts`, new, failing first, then `entries.ts`. Cases: every row of the design's Strings that an entry uses
- [ ] 5.2 `src/app/collectionList.test.ts` and `home.test.ts`, failing first, then `CollectionPicture.vue`, `CollectionIcon.vue`, `CollectionEntryCard.vue`, and `CollectionListView.vue`. Cases: every "Collection In Pictures" and "Collection List Search" scenario that needs no real layout; a picture address that is not `https`; the pencil's two destinations; Home and the list share one answer in Printings and in Cards; a card added by hand, with and without a set and number; the empty state; the totals line for one copy, none priced, and stale prices; one filled button
- [ ] 5.3 The same file, failing first, then loading in parts. Cases: 120, then 240, by button and by the observer; focus kept, and moved to the first new entry when Show More leaves; a new search, filter, order, or unit starts again and a layout does not; Back shows as many as before
- [ ] 5.4 `src/app/collectionList.test.ts`, `quickAdd.test.ts` (which reads the tiles), and `src/features/collection/productEvents.test.ts`, failing first, then `CollectionAddMenu.vue`, and the add tiles and `AnalyticsPanel.vue` removed. Cases: both "Collection Add Menu" scenarios; a press outside, focus leaving, and a page change close it; the three events; no event for Quick Add or Import And Export; "Keep analytics off the collection page"
- [ ] 5.5 Evidence: `pnpm run frontend:check` passes; record the collection budget group's figure and each dropped assertion

## 6. Filters

Review tier: T1. Consumes group 5.

- [ ] 6.1 `src/app/collectionList.test.ts`, failing first, then `CollectionFiltersDialog.vue` and the chips. Cases: every "Collection List Filter Controls" scenario; a burst of choices fetches once; the set field finds by name and by code; focus after a chip is removed; Escape returns focus; both clear buttons on an empty result; the six mana symbols, equal to `symbology.v1.json`, with each name spoken once
- [ ] 6.2 Evidence: `pnpm run frontend:check` passes; record the budget figure

## 7. The Card Page And The Way Back

Review tier: T2: it deletes, and it moves focus after navigation.

- [ ] 7.1 `src/features/collection/listReturn.test.ts`, failing first, then `listReturn.ts`. Cases: today's; an entry found by print, by Oracle card, and for a manual card; another copy looked at, edited and saved, and cancelled; browser Back between two copies; a card outside the visit; a save that moves copies to another card, in Cards; the order of fallbacks after a delete
- [ ] 7.2 `src/app/collectionEdits.test.ts` and `collection.test.ts`, failing first, then `CollectionDetailView.vue`, `CollectionFormView.vue`, and `CollectionListView.vue`. Cases: every "Collection Card Page" and "Return To The Collection List" scenario, and "Confirm a delete"; the delete's detail with and without other copies; a delete that answers not found, which returns to the list with "{name} was already deleted.", or a conflict, which keeps the question open; no flash of Card Not Found; two groups that differ only in notes; a card with no set or number; a delete answered after the owner left the page; the actions slot keeps its place and props
- [ ] 7.3 Evidence: `pnpm run frontend:check` passes; record the budget figure

## 8. Browser Journeys And Documents

Review tier: T1.

- [ ] 8.1 `e2e/collection-list.e2e.ts`, new, with a fresh user on the `accounts` server, as `collection-edits.e2e.ts` does. Journeys: the grid with real pictures and one that fails; Cards and List remembered after a reload; a filter chosen, reloaded, and cleared; more than 120 printings scrolled, one opened, and both Back and Back To Collection finding it; a delete from the card page
- [ ] 8.2 `e2e/accessibility-matrix.e2e.ts`: rows for the grid, the list, the open filter dialog, the open Add menu, and the card page. Check 320, 390, and 1440 pixels for sideways scrolling and the column counts. Move the other journeys that use the old rows, tiles, or panel, `catalog-journeys.e2e.ts` included
- [ ] 8.3 `README.md` (the analytics panel on `/cards`, and the list route), `docs/architecture.md` (the route table, Collection Routes, the catalog contracts, and the analytics Browser app paragraph), `docs/design/design-system.md` (the picture grid, the switches, the Add menu, the icons, the count and list of dialogs, and the shared-component gaps it lists), and `docs/development/development.md` (the storage rule)
- [ ] 8.4 On the `grimoire-validate` stack, with 11,718 made-up copies over 4,528 printings, time ten list reads of `main` and of this branch, and one with a color and a type filter; record the medians and the compressed sizes
- [ ] 8.5 Evidence: the changed journeys pass in a `pnpm validate` run

## 9. Review And Acceptance

- [ ] 9.1 Independent review of the whole change at T2 until no material findings remain, recorded in the Review Record
- [ ] 9.2 With `main` merged in, `pnpm validate`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate collection-in-pictures --strict`, and `git diff --check` pass; record each
- [ ] 9.3 Use the page by hand on the `grimoire-validate` stack at desktop and phone width, beside the approved pictures, and record what differs
- [ ] 9.4 With the owner's OK, merge into `main` and archive with spec sync
