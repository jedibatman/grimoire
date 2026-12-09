## Why

An owner cannot look up what they own. `/cards` lists every group with no search box, and the browser list route takes only `sort` (`src/backend/Grimoire.Server/Features/Collection/Internal/Http/CollectionEndpoints.cs`). The catalog pages show no owned counts, so an owner at a card show or sorting a binder has to leave the catalog to check whether they already have a card.

Adding a card is slow. Every add goes through a form: the catalog's add-print dialog or `/cards/new`. Entering a stack of cards one at a time means a dialog, four fields, and Save for each card.

This is change 3 of the product roadmap, "Collection Lookup And Quick Add". The owner made five decisions for it on 12/8/2026 (design, Owner Decisions).

**Status: drafted 12/8/2026; plan approved 12/8/2026; built 12/8/2026; whole-change review in progress.**

## What Changes

- **Collection search.** `/cards` gains a search field. The browser list route takes `q` and returns only the groups whose card name, set code, or notes contain it, ignoring case. The summary tiles still count the whole collection, and the status line says how many groups match ("3 of 412 groups match “bolt”, by name."). The address keeps the search (`/cards?q=bolt`).
- **Owned counts in the catalog.** Each catalog search result shows "Owned: N" (every print of the card) or "Not Owned". Each print row on a catalog detail page, and the featured print, shows that print's count. A count links to the collection, searched for the card. One new browser route answers the counts: `GET /app-api/collection/owned-counts?oracle_card_ids=…`.
- **Add One from the catalog.** Beside each count on a catalog detail page, an "Add One" button saves one copy of that print (print default finish, Near Mint, no notes) with no dialog. A notice confirms it ("Added 1 Lightning Bolt (M10 #146). You now own 5.") and offers Undo. The add-print dialog stays for the full form.
- **A Quick Add page.** `/cards/quick-add`, linked from the collection page's add tiles: type a name, arrow to the card, press Enter, and one copy is saved; focus stays in the box for the next card. Settings above the box (Finish, Condition, Set) stay until changed and live in the address. Each add is listed under "Added This Visit" with Undo.
- **Exact Undo.** Undo removes exactly the copies an add created and nothing else. The browser create answer now carries the inserted copy identifiers, and a new route, `POST /app-api/collection/undo-add`, deletes those copies if they still exist, belong to the owner, and were not edited since.
- **Extension seams for the Deck Builder Loop change.** Two catalog slots (`catalogResultExtrasSlotKey`, `catalogPrintExtrasSlotKey`) and one collection slot (`collectionCardActionsSlotKey`), each an array of components that feature manifests declare. This change fills the two catalog slots; the collection slot ships empty.
- **Product events.** `collection_card_created` gains the surface `quick_add` and the save mode `add_one`, and a new event, `collection_add_undone`, records an Undo that removed a copy.

The public API is unchanged: `/api/v1/cards` ignores `q`, and its create answer keeps its shape.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `collection-management`: gains collection search, the owned count lookup, the added copy identifiers on the browser create, and exact add undo; "Whole-Group Deletion" and "Serialized Group Mutation" change to admit the undo.
- `vue-frontend-application`: gains the collection search, catalog owned counts, Add One, the Quick Add page, and the extension seams; "Collection Experience", "Feature-Owned Frontend Registration", "Deck Card Undo", and "Analytics Entry And Product Instrumentation Experience" change to admit them.
- `analytics-and-operations`: "Product Event Recording" gains the surface, save mode, and event above.
- `modern-dotnet-platform`: "Collection Feature And Collection Table" names the two browser-only lookup routes and the collection's own catalog contract.
- `delivery-and-operability`: "Collection Diagnostics" gains the undo and lookup refusal events (`1740`, `1741`).

`catalog-management` and `public-api` are unchanged (design, Context).

## Impact

- **Backend:** the collection feature's endpoints, read service, mutation service, SQL, and representations; one new consumer-named catalog contract and its `CollectionSupport` implementation; the analytics product-event rule and its diagnostic token lists; the collection diagnostic block. No schema change: `public.cards` keeps its version 1 shape.
- **Frontend:** the collection list, the catalog list and detail views (rendering the seams only), a new Quick Add view, two catalog slot providers, the collection API adapter, the shared slot keys, the feature manifest type and collector, the shell, and the product-event union.
- **Generated contracts:** `src/backend/Grimoire.Server/openapi/grimoire.json` and `src/frontend/src/api/generated/schema.ts` change; `grimoire-public.json` must not.
- **Documents:** `README.md`, `docs/architecture.md`, `docs/design/design-system.md`, and `docs/operations/operations.md`.
- **Coordination:** `docs/architecture.md` is shared with the `building` change `track-and-shorten-validation`. The `planned` change `clone-migrated-test-databases` owns `PostgreSqlFixture.cs` and `CollectionTransportPostgreSqlWorld.cs`; this change edits neither and keeps the two service interfaces that world decorates unchanged (design, Decision 9).
- **Coordination with `response-compression`:** that change will compress `/app-api/collection/cards`; this change's list answer carries no echo of `q`. Whichever change lands second confirms that in review.
- **Scripts:** `scripts/stack/checks/collection.mjs` gains anonymous probes for the two new routes, and `scripts/perf/analytics/lib/workloads.mjs` reads the browser create's new `data.id`.
- **Not in scope:** search on `/api/v1`, fuzzy or prefix matching, owned counts in deck search (the Deck Builder Loop change may call the new route), a bulk or list paste on Quick Add, and Undo for any other collection change (design, Non-Goals).
