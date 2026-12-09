This design adds a search box to the collection, owned counts to the catalog, a one-press Add One on catalog print rows, and a Quick Add page for entering a stack of cards from the keyboard. Every add made by those paths can be undone exactly. The backend gains a `q` on the browser list route, two browser-only routes (owned counts and exact undo), and the inserted copy identifiers on the browser create; the public API does not change. The frontend gains three array-valued extension slots that the Deck Builder Loop change also fills. The owner made the five product decisions on 12/8/2026 and approved the smaller defaults the plan makes on 12/8/2026 (Defaults For Owner To Confirm). Status: built 12/8/2026; whole-change review in progress.

## Context

What the code does today, read on 12/8/2026 on `main`:

- **The collection list has no search.** `GET /app-api/collection/cards` binds only `sort` (`CollectionEndpoints.BindSort`: the last value, `value_desc` or the default). `CollectionReadService.ListAsync` reads every group of the owner through `CollectionSql.ListGroupsAsync`, values each, and computes the stats over all of them. The view's status line reads "Showing N groups, by name." (`features/collection/CollectionListView.vue`). `stats.unique_cards` is the group count (`CollectionAggregatesProductRule.Aggregate`).
- **The owned-copy count contract has no per-print answer.** `ICollectionOwnedCopyCounts.GetOwnedCopyCountsAsync` (in `Features/Collection/Contracts/CollectionContracts.cs`, used by the deck report) answers Available with a count per Oracle card, or Unavailable. Its implementation (`CollectionOwnedCopyCounts`) reads the owner's per-print counts for every print (`CollectionSql.PrintCountsSql`) and then asks Catalog for every print's Oracle card through `ICatalogPrintLookup.GetValuationInputsAsync`. `ICatalogPrintLookup` has one consumer, Collection.
- **The browser create answers a bare summary.** `POST /app-api/collection/cards` answers `201` with a bare `CollectionCardSummary` (`TypedResults.Created(..., card)`); `POST /api/v1/cards` answers `CollectionCardResponse` (`{"data": …}`). The doc comment on `CollectionCardResponse` says it is also the browser create and update answer, which the code does not do. The adapter's `createCollectionCard` checks the bare shape (`isSummary`).
- **A create inserts one row per copy and keeps no record of which.** `CollectionMutationService` makes `quantity` new identifiers, inserts them with `inserted_at = updated_at = @now` (`CollectionSql.InsertCopiesSql`), and answers the group under the identifier whose text is smallest by ordinal comparison (`CollectionResizingProductRule.Lowest`, declared in `Rules/CollectionOrderingProductRule.cs`). An update sets `updated_at = @now` on every copy it keeps (`UpdateCopiesSql`, the only `UPDATE public.cards` in the backend). `CollectionMutationOutcome.Succeeded(CollectionCardSummary Card)`, declared with `ICollectionMutationService` in `Internal/Mutation/CollectionMutationService.cs`, carries no identifiers; the service class is in `Internal/Mutation/CollectionMutations.cs`. Mutations run in `CollectionMutationRunner`: an owner advisory lock, READ COMMITTED, one retry after a deadlock or a failed re-verification, then `409` `collection-conflict`.
- **Catalog replacement unlinks copies without an update.** `cards_catalog_print_id_fkey` is `ON DELETE SET NULL` (`CollectionShapeDdl.cs`), so a catalog import that drops a print clears `catalog_print_id` on its copies without moving `updated_at`.
- **The collection services are registered by type.** `CollectionModule.cs` has `AddSingleton<ICollectionReadService, CollectionReadService>()` and `AddSingleton<ICollectionMutationService, CollectionMutationService>()`. The test world's `Decorate` (`CollectionTransportPostgreSqlWorld.cs`) replaces only a registration made by type and throws otherwise.
- **Two scripts read collection routes.** `scripts/stack/checks/collection.test.mjs` asserts that `COLLECTION_BROWSER_PROBES` in `scripts/stack/checks/collection.mjs` equals every documented `/app-api/collection` operation in `grimoire.json` (seven today), and each probe expects an anonymous `401`. `scripts/perf/analytics/lib/workloads.mjs` reads `response.body.id` from the browser create.
- **Two collection requirements speak for every delete and mutation.** "Whole-Group Deletion" says a delete through a copy identifier removes the whole group, and "Serialized Group Mutation" lists create, update, and delete. Both are modified so the undo fits them.
- **Undo exists only on the deck canvas.** "Deck Card Undo" in `vue-frontend-application` ends "No other action offers Undo", and the design guide (`docs/design/design-system.md`, Action Notices and Known Gaps) lists "adding a card from search" among the changes that cannot be undone.
- **The catalog slots hold one component each.** `src/frontend/src/shared/catalogExtensions.ts` declares `catalogListContextSlotKey`, `catalogListBannerSlotKey`, and `catalogPrintActionSlotKey` as `InjectionKey<Component<…>>`. `app/AppShell.vue` imports the collection loaders from `@/features/collection` and provides each through `defineAsyncComponent`. `app/routeViews.ts` lists the same loaders as `shellSlotLoaders`, and `routeViews.test.ts` reads the shell's source to keep the two in step. A feature manifest (`shared/featureManifest.ts`) has `routes` and `nav` only.
- **Catalog results and print rows.** A catalog search item (`CatalogOracleCardSummary`) has `id`, `name`, `display_print_id` (nullable), `display_print`, and `print_count`. With a set or rarity filter active, the display print is the first family representative among the matching prints (`DisplayPrintProductRule.ChooseDisplayPrint`), so a search limited to one set shows a print of that set. `CatalogPrintRow.vue` is one `RouterLink` with no id; `CatalogDetailView.vue` renders it in the Prints panel's families, variations, and special prints, and the print action slot beside the featured print.
- **Browser storage holds the theme only.** "Bounded Frontend Payload And Browser Storage" limits Local Storage to `grimoire:theme`, so any setting that must outlive a press has to live in the URL.
- **Analytics.** The vocabulary lives in three places that change together: `AnalyticsProductEventVocabulary` and `AllowedSurfaces` in `Features/Analytics/Internal/Rules/AnalyticsProductEventProductRule.cs` (`collection_card_created` allows `card_form` and `catalog_show`; `TakeSaveMode` accepts `save` and `save_and_add_another`), the token arrays `AnalyticsEventNames` and `AnalyticsEventSurfaces` in `Infrastructure/Diagnostics/DiagnosticEvents.Analytics.cs`, and the `ProductEvent` union in `src/frontend/src/api/productEvents.ts`. The admin labels are in `features/admin/analyticsPresentation.ts`.
- **Diagnostics.** The collection block is `1700`–`1799`, with sub-blocks for shape (`1700`–`1709`), mutations (`1710`–`1719`), unavailable (`1720`–`1729`), and import (`1730`–`1739`). `1740`–`1749` is free.
- **Conditions** are labelled Mint, Near Mint, Light Played, Moderately Played, Heavily Played, and Damaged (`features/collection/presentation.ts`). `defaultFinish` in `features/collection/formState.ts` is the first of the print's finishes in the order nonfoil, foil, etched, else nonfoil.
- **Tests this change must not break.** `tests/Grimoire.Server.IntegrationTests/Collection/CollectionTransportPostgreSqlWorld.cs` is owned by the planned change `clone-migrated-test-databases` and decorates `ICollectionReadService` and `ICollectionMutationService`, so neither interface's members may change. `features.test.ts` pins every feature's sections. `ArchitectureBoundaryTests` lists the Collection internal areas (`Http`, `Import`, `Mutation`, `Persistence`, `Reading`, `Rules`) and accepts a Catalog internal area whose name ends in `Support`.
- **No `openspec/config.yaml`** exists; the change follows the archived `2026-12-07-streamline-navigation-and-home` for its shape.

`catalog-management` is unchanged: the catalog routes, search, and display print rule stay as they are; only the catalog views render the new slots. `public-api` is unchanged: `/api/v1/cards` ignores `q` and keeps its create answer.

## Owner Decisions (12/8/2026)

The owner made five decisions on 12/8/2026, each the recommended option. They are final:

1. **Collection search** matches the card name, the set code, and the notes, as a case-insensitive substring, on the server.
2. **Owned counts** show on catalog list results, per Oracle card ("Owned: N" or "Not Owned"), and on catalog detail print rows, per print, with an "Add One" button.
3. **Quick add has both paths:** a dedicated Quick Add page (type-ahead, a keyboard loop, an "Added This Visit" log), and Add One from catalog detail print rows with the notice "Added 1 {name} ({SET} #{number}). You now own {n}." and Undo.
4. **Exact Undo** removes exactly the copies that add created, nothing else.
5. **Quick Add settings:** Finish (Print Default or Foil), Condition, and Set (limits the type-ahead and the print choice to one set).

Standing decisions apply (`docs/decisions/0007-frontend-design-system.md`, `docs/decisions/0008-interface-copy-conventions.md`): Title Case labels, one filled action per view, no ellipses on buttons, foundation tokens only, no new dependency.

The seams with the Deck Builder Loop change (change 4) were agreed with that change's planner and are written verbatim under Interfaces, Group 5 Produces.

## Goals / Non-Goals

**Goals:**

- An owner finds a card in their collection by typing part of its name, its set code, or a word from its notes.
- An owner on any catalog page sees how many copies they own without leaving it.
- An owner adds one copy of a print in one press, and a stack of cards without touching the mouse.
- A mistaken add is undone exactly, and Undo never removes a copy the owner kept or changed.
- The Deck Builder Loop change can add its own controls to catalog results, print rows, and the collection detail page without editing a catalog or collection view.

**Non-Goals:**

- Search on `/api/v1/cards`, prefix or fuzzy matching, search over the oracle text, and a paged collection list.
- Owned counts on deck search results, a deck page, or Home. The Deck Builder Loop change may call the owned-counts route.
- Rewriting `ICollectionOwnedCopyCounts` on top of the new catalog contract. It stays as it is for the deck report.
- A list paste or CSV-like entry on Quick Add; the importer covers that.
- Undo for an edit, a delete, an import, or an add made from the full form or the add-print dialog.
- Moving the three existing single-component catalog slots to the new array form.
- A product event for a search or for opening Quick Add (Defaults For Owner To Confirm, 7).

## Global Constraints

Every value here is exact. An implementer who finds a string, route, field, or limit missing stops and reports it.

### Routes

| Method And Path | Policy | Answers |
| --- | --- | --- |
| `GET /app-api/collection/cards?sort=&q=` | authenticated user | `200` list; `400` validation on `q`; `401`; `503` collection unavailable |
| `GET /app-api/collection/owned-counts?oracle_card_ids=` | authenticated user | `200` counts; `400` validation on `oracle_card_ids`; `401`; `503` collection unavailable |
| `POST /app-api/collection/cards` | authenticated user, request protection | `201` create answer (below); other answers unchanged |
| `POST /app-api/collection/undo-add` | authenticated user, request protection | `200` undo answer; `400` validation on `copy_ids`; `401`; `400` antiforgery and `409` principal-changed (request protection); `409` collection conflict; `413` payload too large (body over 262,144 bytes); `503` collection unavailable |

The collection gate runs before any parameter is bound, as it does today, so an unavailable collection answers `503` whatever the query.

### Search Parameter `q`

- The last value wins, as for `sort`. It is trimmed. Blank, or absent, means no filter.
- More than 200 Unicode code points after trimming answers `400` validation `{"q": ["should be at most 200 character(s)"]}`.
- A group matches when its card name, its set code, or its notes contains `q`, comparing both sides lower-cased by the invariant culture with an ordinal comparison. A group with no notes or no set code is matched on its other fields.
- The answer's `data` holds only the matching groups, in the requested sort. `meta.stats` and `meta.pricing` describe the whole collection. The answer's shape does not change and never echoes `q`: `meta` gains no member, and without `q` the answer is byte-identical to today's. The page takes `q` from its URL and the counts from `data.length` and `meta.stats.unique_cards`.

### Owned Counts

- `oracle_card_ids` is one parameter holding comma-separated identifiers; the last value wins. Each identifier is a hyphenated UUID in any letter case, trimmed.
- Errors, each under the key `oracle_card_ids`: absent or blank, "can't be blank"; more than 50 identifiers, counted before duplicates are removed, "should have at most 50 item(s)"; any identifier that is not a hyphenated UUID, "is invalid".
- Answer: `{"data": [{"oracle_card_id": "…", "copies": 5, "prints": [{"catalog_print_id": "…", "copies": 3}]}]}`.
  - One entry per distinct requested identifier, in request order, lower-case.
  - `copies` counts every copy of the owner whose catalog print belongs to that Oracle card, in any finish and condition. A print-less copy never counts. An unknown identifier, or one the owner holds no copy of, answers `0` and `"prints": []`.
  - `prints` lists each print of that Oracle card the owner holds at least one copy of, sorted by the identifier's text.

### Browser Create Answer

`201` with `{"data": <CollectionCardSummary>, "added_copy_ids": ["…"], "print_copy_count": 5}`:

- `data` is the summary the public create answers under `data`, unchanged.
- `added_copy_ids` holds the identifiers of the rows this create inserted, lower-case, sorted by their text with an ordinal comparison (the comparison `CollectionResizingProductRule.Lowest` uses), so the first is the one `Lowest` picks; its length is the request's `quantity`.
- `print_copy_count` is the owner's copies of the created group's catalog print after the create, in any finish and condition, counted in the create's transaction; `null` when the group has no catalog print.

### Exact Undo

- Body: `{"copy_ids": ["…"]}`, 1 to 5000 hyphenated UUIDs. Errors, each under `copy_ids`: absent, empty, or `null`, "can't be blank"; any member not a hyphenated UUID string, a body that is not a JSON object, malformed JSON, or a content type other than JSON, "is invalid" (the browser transport's `BadBody` and `UnsupportedMediaType` convention in `CollectionTransports.cs`, answered under `copy_ids` instead of `card`); more than 5000 members, "should have at most 5000 item(s)". Duplicates are counted once.
- In the collection mutation runner, under the owner's lock: lock the owner's rows among `copy_ids`, then delete each whose `updated_at` equals its `inserted_at`.
- Answer `200` `{"removed_copies": 2, "changed_copies": 1, "missing_copies": 0}`: removed, deleted now; changed, still present but edited since it was inserted (kept); missing, not found for this owner (another owner's identifier counts as missing, so the answer never says whether it exists).
- Mutation observers are told of a delete only when `removed_copies` is at least 1.
- The route is described as the create route is: `.ProducesUnsafeBrowserFailures()` and `.WithProblemTypes(StatusCodes.Status409Conflict, CollectionProblemTypes.Conflict, ProblemTypes.PrincipalChanged)` (`CollectionEndpoints.cs`). Request protection answers `409` `principal-changed` and `400` `antiforgery` (`AppApiRequestProtection.cs`); it never answers `403`.
- The route carries a request size limit of 262,144 bytes (5,000 identifiers of 38 quoted bytes each, plus room), enforced while the body is read and answered `413` `payload-too-large`, as the import routes do (`WithBodyLimit`, today a `private static` in `CollectionImportEndpoints.cs`, made `internal` so both endpoint files use it).
- **Invariant:** every statement that changes a copy sets `updated_at` later than its `inserted_at`. Today that is `UpdateCopiesSql` alone, through one shared expression, `GREATEST(@now, inserted_at + interval '1 second')`; a test fails when any `UPDATE public.cards` in the backend does not use it.
- A copy whose print a catalog replacement removed has `catalog_print_id` cleared by `ON DELETE SET NULL` with `updated_at` unmoved, so Undo still removes it. This is intended: the owner did not change the copy, and it is still the copy the add created.

### Diagnostics

| Event | Name | Level | Fields |
| --- | --- | --- | --- |
| `1740` | `CollectionAddUndone` | Information | `requestedCopies` (the distinct identifiers listed, so duplicates count once), `removedCopies`, `changedCopies`, `missingCopies`, `elapsedMs` |
| `1741` | `CollectionLookupRefused` | Information | `route` (`list`, `owned_counts`, or `undo_add`), `fields` (the failing field keys) |

A deadlock retry and an exhausted retry of the undo log `1713` and `1714` with kind `undo_add`. No event carries a card name, set code, collector number, note, identifier, or submitted value.

### Product Events

| Change | Value |
| --- | --- |
| `collection_card_created` allowed surfaces | `card_form`, `catalog_show`, `quick_add` |
| `saveMode` values | `save`, `save_and_add_another`, `add_one` |
| New event `collection_add_undone` | surfaces `quick_add`, `catalog_show`; acquisition context optional; no metadata |
| Admin labels | `collection_add_undone`: "Collection add undone"; surface `quick_add`: "Quick add" |

`AnalyticsEventNames` gains `collection_add_undone`; `AnalyticsEventSurfaces` gains `quick_add`.

When each is sent:

- Add One on a catalog print row: `collection_card_created` on `catalog_show`, `saveMode` `add_one`, `quantity` the group's copy count from the answer, `catalogPrintId`, and the page's acquisition context when its URL carries one.
- An add on Quick Add: `collection_card_created` on `quick_add`, `saveMode` `add_one`, `quantity` as above, `catalogPrintId`, no acquisition context.
- An Undo whose answer has `removed_copies` of at least 1: `collection_add_undone` on the surface the add was made on, with the same acquisition context as the add.

### Frontend Routes And URL

| Path | Name | Title | Section |
| --- | --- | --- | --- |
| `/cards?q=` | `collection` (existing) | Collection | collection |
| `/cards/quick-add` | `collection-quick-add` | Quick Add | collection |

- `/cards`: `q` is the first value, trimmed; blank is dropped. The view sends it only when it is 1 to 200 code points. Changing the sort keeps `q`: `setSort` writes the new `sort` with the current `q` carried forward, and clearing the search keeps `sort`.
- `/cards/quick-add`: `finish` is `foil` or dropped (Print Default); `condition` is one of `mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`, or dropped (Near Mint); `set` is trimmed and upper-cased, 1 to 32 letters or digits, or dropped (Any Set), and is dropped with a history replace when the catalog's set options load without it. The type-ahead text is never in the URL.
- These rules live with the other collection URL rules in `src/frontend/src/shared/collectionUrlContext.ts`.

### Collection List Strings

| Place | Text |
| --- | --- |
| Search label | Search Your Collection |
| Search hint | Matches card names, set codes, and notes. |
| Status, matches | `{n} of {total} groups match “{q}”, {order}.` (`group matches` when `{total}` is 1; `{order}` is "by name" or "highest value first"; `{total}` is `meta.stats.unique_cards`) |
| Status, none | `No groups match “{q}”.` |
| Status, too long | Search text can be at most 200 characters. |
| No-match panel heading | No Matching Cards |
| No-match panel button | Clear Search |
| Add tile, title (`add-title`) | Quick Add |
| Add tile, lead (`add-lead`) | Type a name, press Enter. |
| Add tile, body (`add-body`) | Add one copy at a time from the keyboard, with finish, condition, and set kept for the next card. |

- The field is a labelled `type="search"` input with `maxlength="200"`. Typing updates `q` with a history replace 300 ms after the last keystroke; Enter applies it at once; clearing it removes `q`.
- Matching text in a card name, set code, or note is wrapped in `<mark class="search-match">`. The page lowers each code point on its own with the invariant rule and highlights only where every code point lowers to one code point, so a mark never splits a character; where lowering would change the length, the field shows without a mark (the group still matches, because the server decides).
- An empty collection keeps its existing empty state; a collection with groups but no match shows the no-match panel, whose button clears `q` and focuses the field.

### Catalog Strings

| Place | Text |
| --- | --- |
| Count, held | `Owned: {n}`, a link to `/cards?q={name}`, with the accessible name `Owned: {n}, {name} in your collection` |
| Count, not held | `Not Owned`, plain text |
| Add One button | `Add One`, a secondary button, with the accessible name `Add One {SET} #{number}` |
| Add notice | `Added 1 {name} ({SET} #{number}). You now own {n}.` with Undo |
| Undo, removed | `Removed the copy of {name} ({SET} #{number}).` |
| Undo, changed (failure) | `The copy of {name} ({SET} #{number}) was changed after it was added, so it was kept.` |
| Undo, missing | `The copy of {name} ({SET} #{number}) is no longer in your collection.` |
| Undo, error (failure) | `The copy of {name} ({SET} #{number}) could not be removed. Remove it from the collection page.` |
| Add, conflict (failure) | `{name} ({SET} #{number}) was not added because the collection changed at the same time. Try again.` |
| Add, unavailable (failure) | `{name} ({SET} #{number}) was not added because the collection is unavailable.` |
| Add, other failure | `{name} ({SET} #{number}) was not added. Try again, or use Add this print for the full form.` (the existing print action's label, `CatalogPrintAction.vue`) |

- `{SET}` is the set code upper-cased; `{n}` is `print_copy_count`.
- The count shows nothing while loading, when the count read fails, and when the collection is unavailable, so the catalog never shows "Not Owned" for a count it does not know.
- The add notice carries the key `collection-add-one`, so a second Add One replaces the first notice and its Undo.
- Add One adds one copy of that print, `finish` the print default (`defaultFinish`), `condition` `near_mint`, no notes, game `mtg`. While its request is in flight the button is `aria-disabled` and keeps its label.

### Quick Add Strings

| Place | Text |
| --- | --- |
| Heading | Quick Add |
| Settings group | Settings |
| Finish | Finish: Print Default, Foil (a radio group) |
| Condition | Condition: the six condition labels (a select) |
| Set | Set: Any Set, then the catalog's sets as "{SET} · {name}" (a select) |
| Type-ahead label | Card Name |
| Hint | ↑↓ choose · Enter add one copy · → pick another print · Shift+Enter open the add dialog |
| Option | `{name} · {SET} #{number}`, then `({print_count} prints)` when more than one, then the Oracle card's owned count as `Owned: {n}` or `Not Owned` (plain text in an option, never a link), or nothing while it is unknown |
| No options | No cards match “{text}”. |
| Search failed | The card search failed. Press Enter to try again. (added during build on 12/8/2026, after the group 8 review) |
| Add button | Add One (the one filled action) |
| Other prints button | Other Prints |
| Full form link | Full Form |
| Foil refused | `{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default.` |
| Log heading | Added This Visit |
| Log summary | `{n} copies added` (`copy` when 1) |
| Log row | `{name} · {SET} #{number} · {Finish} · {Condition}` then `Now {n} owned` and Undo |
| Log row after Undo, removed | `{name} · {SET} #{number}` then `Removed` |
| Log row after Undo, changed | `{name} · {SET} #{number}` then `Kept: changed since it was added`, with no Undo |
| Log row after Undo, missing | `{name} · {SET} #{number}` then `Already removed`, with no Undo |
| Log row after Undo, error | unchanged, with Undo still offered |
| Add, other failure on Quick Add | `{name} ({SET} #{number}) was not added. Try again, or use Full Form.` |
| Empty log | Nothing added yet. |

- The type-ahead is an ARIA combobox with a listbox of up to 8 options, searching once the text has 2 code points, 250 ms after the last keystroke, through `searchCatalogCards({ q, sets })` with the Set setting. The option's print is the result's display print.
- The first option becomes active when results for the current text arrive; Enter while results for the current text are pending waits for them and then adds the first option; Enter never adds an option from earlier text. With no option for the current text, Enter adds nothing.
- Enter on an option adds one copy of its print with the settings; Shift+Enter, or Full Form, opens the catalog's existing add-print dialog for that print, `/catalog/mtg/cards/{oracleCardId}?add_print=true&catalog_print_id={printId}&acquisition_context=single_card` (`add_print` normalizes to `true` or `1`; `catalog_print_id` must name a print on that Oracle page, which every print of the card is). The dialog opens with the print's own defaults: it reads no finish or condition from the URL. Full Form is a collection-owned link into the catalog, not a catalog link, so the rule that catalog links never carry `add_print` is untouched; Right Arrow, or Other Prints, lists that card's prints (limited to the Set setting) in the same listbox, and Escape returns to the card options.
- Finish Foil is refused in the page, before any request, when the print's finishes lack `foil`.
- After an add the text stays and is selected, focus stays in the field, and the result is announced through `announce()` ("Added {name} ({SET} #{number}). Now {n} owned."). Quick Add raises no notice for a successful add; failures use the catalog strings above in the page's status line.
- The log keeps the visit's adds in memory, newest first, and is lost on leaving the page. Undo on a row sends that row's `added_copy_ids` and reports with the Undo strings above through `announce()`. After an Undo that answers removed, changed, or missing, the row shows its result above and focus moves to the Card Name field, because the row's Undo button is gone; after an Undo that fails, the row keeps its Undo, focus stays on it, and the error string is announced.

## Decisions

### 1. Search Filters In Memory, After The Stats

The list read already loads every group and values it to compute the stats, and the stats must describe the whole collection. Filtering the same groups in memory adds no query and keeps the order rule in one place. A SQL `ILIKE` filter would need a second, unfiltered aggregate query for the stats, and lower-casing in PostgreSQL and in .NET can differ for a few scripts. The cost is the full read on every search keystroke after the debounce; Home and the collection page pay it today on every load.

### 2. A New Internal Search Read, Not A Changed Interface

`CollectionReadService` gains a second interface, `ICollectionSearchReads`, with `SearchAsync(owner, sort, query, locale, ct)`. The endpoint calls it when `q` is non-blank and `ListAsync` otherwise. `ICollectionReadService` keeps its members, so the decorators in `CollectionTransportPostgreSqlWorld.cs`, owned by another change, still compile. The registrations `AddSingleton<ICollectionReadService, CollectionReadService>()` and `AddSingleton<ICollectionMutationService, CollectionMutationService>()` in `CollectionModule.cs` stay exactly as they are, because the world's `Decorate` replaces only a registration made by type. Each new interface (`ICollectionSearchReads`, `ICollectionOwnedCountReads`, `ICollectionAddUndo`) gets its own registration by type, for example `AddSingleton<ICollectionSearchReads, CollectionReadService>()`; no registration resolves another's instance through a factory. The services hold no state, so a second instance is harmless.

### 3. Owned Counts Ask Catalog For One Oracle Card's Prints

Owned counts go the other way from `ICollectionOwnedCopyCounts`: from the requested Oracle cards to their prints, then one grouped count of the owner's copies on those prints (`catalog_print_id = ANY(@prints)`). The catalog contract is new and named for its consumer, as "Per-Consumer Catalog Contracts" requires: `ICollectionCatalogOraclePrints` in `Features/Catalog/Contracts/CollectionCatalogOraclePrints.cs`, implemented in `Features/Catalog/Internal/CollectionSupport/`, with a registration type that implements `ICatalogSupportRegistration`. It is the first type to do so; `DeckSupport` and `PlaytestSupport` register through extension methods. Either is allowed; the interface keeps discovery by reflection exercised.

### 4. Create Reports Its Copies; Undo Deletes Only Untouched Ones

Undo has to remove exactly what the add created. The create already knows the identifiers it inserted, so `CollectionMutationOutcome.Succeeded` gains two init-only properties with defaults, `AddedCopyIds` (empty) and `PrintCopyCount` (`null`), set only by a create. No constructor or interface changes. The browser create answers them; the public create does not.

The undo deletes a listed copy only when `updated_at = inserted_at`, because an update stamps `updated_at` on every copy it keeps. A copy that was edited is kept and counted as changed, so Undo never reverses the owner's later work. Copies added by a later create, or by an import, are new rows with other identifiers, so they are never touched.

The two columns keep whole seconds, so an edit in the same second as the add would look untouched. `CollectionSql.UpdateCopiesSql` therefore sets `updated_at = GREATEST(@now, inserted_at + interval '1 second')`, which makes every edited copy differ from its insert time. This is the only change to an existing write. The rule is kept as an invariant (Global Constraints, Exact Undo) and guarded by a test over every `UPDATE public.cards` in the backend. Catalog replacement's `ON DELETE SET NULL` clears a copy's print without moving `updated_at`, and Undo still removes that copy; this is intended, and a scenario and a test say so.

### 5. The Undo Runs In The Mutation Runner

The undo takes the owner's advisory lock, as every collection mutation does, so it cannot interleave with an edit of the same copies. It reuses the runner's single retry and its `409` collection conflict. Its own diagnostic (`1740`) carries the three counts, because `1710`'s fields (one group's size) do not fit a delete across groups.

An undo that removes at least one copy ends in the runner's `Commit`, which commits, logs `1740`, and notifies the observers of a delete. An undo that removes nothing ends in `Done`: the runner rolls the transaction back (nothing was written), notifies no observer, and the undo's answers still log `1740` and answer `200` with the counts (`CollectionMutationRunner.cs`, the `Done` case calls `answers.Refused`). The runner's `PrintReferenceRemoved` and `OwnerRemoved` answers map to `InvalidOperationException` for the undo, because a delete cannot trip either foreign key; reaching one is a defect, answered as a server error.

### 6. Counts Are Batched Per Page, Cached Per Oracle Card

Each slot instance asks for one Oracle card's counts through a batched loader in the collection feature. The loader collects the identifiers asked for in one macrotask, sends them in requests of at most 50, and fills one query per Oracle card under `collectionQueryKeys.ownedCounts(owner, oracleCardId)` (`['collection', owner, 'owned-counts', oracleCardId]`) with a 30 second `staleTime`. A catalog page of 20 results sends one request. Because the key starts with `collectionQueryKeys.all(owner)`, every collection mutation's existing invalidation refreshes the counts.

### 7. The Extension Slots Are Arrays Declared In Manifests

The agreed seams are arrays, so a second feature can add to a slot without editing the first. A manifest gains an optional `extensions` member naming loaders by slot. `app/features.ts` collects them across features, sorted by `order` then feature directory, and `featureProblems` reports a malformed entry. `app/AppShell.vue` provides each slot as `loaders.map((load) => defineAsyncComponent(load))`, an empty array when no feature fills it. The catalog and collection views inject the arrays and render each component in order, so a view with no provider renders nothing. The three existing single-component slots stay as they are.

### 8. The Catalog Renders Its Slots Without Knowing The Collection

`CatalogListView.vue` renders the result extras in each result after its stats, only when the result has a `display_print_id`, because the agreed props require one. `CatalogDetailView.vue` renders the print extras after each `CatalogPrintRow` inside its list item, outside the row's link, and once in the featured panel for the shown print. The collection's print extras component reads the print's set code, collector number, and finishes from `listCatalogCardPrints`, cached under `['collection', 'catalog-prints', oracleCardId]`, because the agreed props carry only identifiers and the name.

### 9. Settings Live In The URL; The Log Lives In The Page

The storage requirement allows only the theme in Local Storage, and a URL survives a reload and can be bookmarked ("my foil binder session"). The log is the visit's history; keeping it in memory means a reload starts a fresh log, and the copies are already saved.

### 10. The Quick Add Page Uses Announcements, Not Notices

Every add on Quick Add would raise a notice, and a stack of thirty cards would fill the stack and its timers. The page has its own log with Undo per row, so a successful add is announced politely and shown in the log; a failure is shown in the page's status line and announced.

### 11. One Build Branch, Groups In Sequence

All groups are built in order on `change/collection-lookup-quick-add/a`. Groups 2 and 3 share the collection endpoints and SQL; groups 6, 7, and 8 share the collection adapter and the URL rules; splitting them would put one file in two branches.

## Interfaces

### Group 2 Produces

`src/backend/Grimoire.Server/Features/Catalog/Contracts/CollectionCatalogOraclePrints.cs`:

```csharp
public interface ICollectionCatalogOraclePrints
{
    /// <summary>Every print of each requested Oracle card, keyed by print, valued by its Oracle card.
    /// An unknown identifier contributes nothing.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> GetPrintOracleCardsAsync(
        IReadOnlyCollection<Guid> oracleCardIds, CancellationToken cancellationToken);
}
```

`Features/Collection/Internal/Reading/`:

```csharp
internal interface ICollectionSearchReads
{
    Task<CollectionListResult> SearchAsync(
        Guid owner, CollectionSort sort, string query, string displayLocale, CancellationToken cancellationToken);
}

internal interface ICollectionOwnedCountReads
{
    Task<CollectionOwnedCountsResult> GetOwnedCountsAsync(
        Guid owner, IReadOnlyList<Guid> oracleCardIds, CancellationToken cancellationToken);
}

/// <summary>Owned counts, or the collection-unavailable outcome with its state.</summary>
internal abstract record CollectionOwnedCountsResult
{
    private CollectionOwnedCountsResult() { }

    /// <summary>One entry per distinct requested identifier, in request order.</summary>
    public sealed record Counted(IReadOnlyList<CollectionOwnedCountEntry> Entries) : CollectionOwnedCountsResult;

    public sealed record Unavailable(CollectionState State) : CollectionOwnedCountsResult;
}
```

`SearchAsync` answers the existing `CollectionListResult`, unchanged, and `CollectionListMeta` gains no member, so the generated `CollectionListMeta` type and the frontend fixtures built on it (`collectionFixtures.ts`) do not change at the end of group 2. The new answer types are the JSON shapes in Global Constraints: `CollectionOwnedCountsResponse(IReadOnlyList<CollectionOwnedCountEntry> Data)`, `CollectionOwnedCountEntry(Guid OracleCardId, int Copies, IReadOnlyList<CollectionOwnedPrintCount> Prints)`, `CollectionOwnedPrintCount(Guid CatalogPrintId, int Copies)`.

### Group 3 Consumes And Produces

Consumes the endpoint helpers group 2 adds. Produces:

```csharp
// Internal/Mutation/CollectionMutationService.cs, beside ICollectionMutationService
internal abstract record CollectionMutationOutcome
{
    /// <summary>The resulting group (create and update).</summary>
    public sealed record Succeeded(CollectionCardSummary Card) : CollectionMutationOutcome
    {
        /// <summary>The copies a create inserted, in ordinal text order; empty for an update.</summary>
        public IReadOnlyList<Guid> AddedCopyIds { get; init; } = [];

        /// <summary>The owner's copies of the group's print after a create; null otherwise.</summary>
        public int? PrintCopyCount { get; init; }
    }
    // … the private constructor and the other nested outcomes, unchanged
}

// Internal/Mutation/CollectionMutationService.cs; implemented by CollectionMutationService in CollectionMutations.cs
internal interface ICollectionAddUndo
{
    Task<CollectionUndoOutcome> UndoAddAsync(
        Guid owner, IReadOnlyCollection<Guid> copyIds, CancellationToken cancellationToken);
}
```

`CollectionUndoOutcome` is `Undone(int Removed, int Changed, int Missing)`, `Conflict`, or `Unavailable`. JSON: `CollectionBrowserCreateResponse(CollectionCardSummary Data, IReadOnlyList<Guid> AddedCopyIds, int? PrintCopyCount)`, `CollectionUndoAddRequest(IReadOnlyList<string>? CopyIds)`, `CollectionUndoAddResponse(int RemovedCopies, int ChangedCopies, int MissingCopies)`, all snake_case.

Group 3 also produces the frontend create adapter (task 3.7), so the app stays valid at the end of the group:

```ts
// api/collection.ts
export function createCollectionCard(card, options?): Promise<ApiOutcome<CollectionCreateResult>>
// CollectionCreateResult = { data: CollectionCardSummary; added_copy_ids: string[]; print_copy_count: number | null }
```

`createCollectionCard`'s two callers (`CatalogPrintAction.vue`, `CollectionFormView.vue`) read `.data` from the new result, and their behaviour does not change.

### Group 4 Produces

The vocabulary in Global Constraints, Product Events. `src/frontend/src/api/productEvents.ts`:

```ts
type SaveMode = 'save' | 'save_and_add_another' | 'add_one'
// collection_card_created: surface 'card_form' | 'catalog_show' | 'quick_add'
// new member:
| { eventName: 'collection_add_undone'; surface: 'quick_add' | 'catalog_show'; acquisitionContext?: ProductEventAcquisitionContext }
```

### Group 5 Produces (The Agreed Seams)

These four seams were agreed with the Deck Builder Loop change and are recorded verbatim:

1. `catalogResultExtrasSlotKey` in `src/frontend/src/shared/catalogExtensions.ts`: type `InjectionKey<readonly Component<CatalogResultExtrasSlotProps>[]>`, props `{ oracleCardId: string; name: string; displayPrintId: string }`, rendered in each catalog list result. This change's owned chip is its first provider.
2. `catalogPrintExtrasSlotKey` (same file): props `{ printId: string; oracleCardId: string; name: string }`, rendered beside each detail print row (outside the row link) and on the featured print. This change's owned count plus Add One is its first provider.
3. `collectionCardActionsSlotKey` in a new `src/frontend/src/shared/collectionExtensions.ts`: props `{ groupId: string; catalogPrintId: string | null; oracleCardId: string | null; name: string }`, rendered in CollectionDetailView's action row. No provider in this change.
   - Providers are arrays collected in `app/features.ts` and provided in `app/AppShell.vue`; both files are `shared` in the write set.
4. Backend route `GET /app-api/collection/owned-counts?oracle_card_ids=…`, bounded at 50 or fewer ids, answering `400` validation `{"oracle_card_ids": ["should have at most 50 item(s)"]}` for too many, and returning per-Oracle-card and per-print counts for the signed-in owner (Global Constraints, Owned Counts).

The code:

```ts
// shared/catalogExtensions.ts
export interface CatalogResultExtrasSlotProps { oracleCardId: string; name: string; displayPrintId: string }
export interface CatalogPrintExtrasSlotProps { printId: string; oracleCardId: string; name: string }
export const catalogResultExtrasSlotKey: InjectionKey<readonly Component<CatalogResultExtrasSlotProps>[]>
export const catalogPrintExtrasSlotKey: InjectionKey<readonly Component<CatalogPrintExtrasSlotProps>[]>

// shared/collectionExtensions.ts
export interface CollectionCardActionsSlotProps {
  groupId: string; catalogPrintId: string | null; oracleCardId: string | null; name: string
}
export const collectionCardActionsSlotKey: InjectionKey<readonly Component<CollectionCardActionsSlotProps>[]>

// shared/featureManifest.ts
export type FeatureExtensionSlot = 'catalogResultExtras' | 'catalogPrintExtras' | 'collectionCardActions'
export const featureExtensionSlots: readonly FeatureExtensionSlot[]
export interface FeatureExtension {
  /** Position within the slot; ties sort by feature directory. */
  readonly order: number
  readonly load: () => Promise<Component | { default: Component }>
}
export interface FeatureManifest {
  readonly routes: readonly RouteRecordRaw[]
  readonly nav: readonly FeatureNavEntry[]
  readonly extensions?: Readonly<Partial<Record<FeatureExtensionSlot, readonly FeatureExtension[]>>>
}

// app/features.ts
export const extensionLoaders: Readonly<Record<FeatureExtensionSlot, readonly FeatureExtension['load'][]>>

// shared/ownerQueries.ts
collectionQueryKeys.list(owner, sort, q = '')   // ['collection', owner, 'list', sort] when q is blank, else [..., q]
collectionQueryKeys.ownedCounts(owner, oracleCardId) // ['collection', owner, 'owned-counts', oracleCardId]
collectionListQuery(owner, sort, q = '')

// api/collection.ts
export function listCollectionCards(sort?, options?, q?: string): Promise<ApiOutcome<CollectionListResponse>>
export function getCollectionOwnedCounts(oracleCardIds: readonly string[], options?): Promise<ApiOutcome<CollectionOwnedCounts>>
export function undoCollectionAdd(copyIds: readonly string[], options?): Promise<ApiOutcome<CollectionUndoAddResult>>
```


### Groups 6, 7, And 8 Consume

Group 6 consumes `listCollectionCards` with `q`, `collectionListQuery`, and the `q` URL rule. Group 7 consumes the two catalog keys, `extensions`, `getCollectionOwnedCounts`, group 3's `createCollectionCard`, `undoCollectionAdd`, and the events of group 4, and produces `features/collection/ownedCounts.ts` (`useOwnedCounts(oracleCardId)`) and `features/collection/addOne.ts` for group 8:

```ts
// features/collection/addOne.ts
export type AddSurface = 'catalog_show' | 'quick_add'
export interface AddOneSettings {
  finish: QuickAddFinish | null            // 'foil', or null for the print's default finish
  condition: CollectionCondition
  acquisitionContext?: ProductEventAcquisitionContext   // the page's; Quick Add sends none
}
export interface AddedEntry {
  print: PrintSummary                      // formState.ts: id, name, setName, setCode, collectorNumber, availableFinishes, oracleCardId, iconSvgUri
  finish: CollectionFinish
  condition: CollectionCondition
  addedCopyIds: readonly string[]          // the create's added_copy_ids
  printCopyCount: number | null            // the create's print_copy_count
  surface: AddSurface
  acquisitionContext?: ProductEventAcquisitionContext
}
export type AddOneOutcome =
  | { kind: 'added'; entry: AddedEntry }
  | { kind: 'foil-refused' } | { kind: 'conflict' } | { kind: 'unavailable' } | { kind: 'failed' }
export type UndoOutcome = { kind: 'removed' } | { kind: 'changed' } | { kind: 'missing' } | { kind: 'failed' }
// A composable, called in a component's setup, because refreshing the collection needs its query client.
export function useAddOne(): {
  addOneCopy(print: PrintSummary, settings: AddOneSettings, surface: AddSurface): Promise<AddOneOutcome> // sends collection_card_created on success
  undoAdd(entry: AddedEntry): Promise<UndoOutcome>                                                       // sends collection_add_undone when removed
}

// features/collection/ownedCounts.ts
export function useOwnedCounts(oracleCardId: MaybeRefOrGetter<string>): ComputedRef<CollectionOwnedCountEntry | null> // null while unknown
export function ownedCountsQuery(owner: string, oracleCardId: string)   // the batched query, for useQueries over several cards
export function printCopies(entry: CollectionOwnedCountEntry, printId: string): number
```

`addOne.ts` saves, undoes, sends the product events, and invalidates the collection queries; it raises no notice, announces nothing, and holds no text. Each caller turns an outcome into its own words and channel: the catalog's print extras raise the notice with key `collection-add-one` and the catalog strings, and Quick Add writes its log, status line, and `announce()` text. Group 8 consumes those and the Quick Add URL rules.

## Review Focus

- **Undo never removes a kept copy.** A copy edited after the add (any field, including an edit in the same second), a copy of another owner, and a copy already deleted are each left alone and counted; only untouched copies the add inserted are deleted.
- **The no-`q` list answer is byte-identical.** Home, the collection page, and the transport fixtures see the same JSON as before, and a searched answer has the same shape with fewer groups; no answer echoes `q`.
- **Counts never say "Not Owned" when they do not know.** While loading, on a failed read, and on `503`, the slot renders nothing.
- **The catalog still imports nothing from the collection.** The lint boundary passes, and with no provider the catalog list and detail pages render exactly as before (a test removes the providers).
- **The public API does not move.** `grimoire-public.json` is unchanged by the regeneration, and `/api/v1/cards` ignores `q`.
- **Owned-count requests are bounded.** A 20-result catalog page sends one owned-counts request; a detail page sends one for its Oracle card; no request carries more than 50 identifiers.
- **The clone-owned test world still compiles.** No member of `ICollectionReadService` or `ICollectionMutationService` changes.
- **Keyboard loop.** On Quick Add a reader can type, choose, add, add again, switch print, undo a log row, and change a setting without the mouse, and focus never drops to the page body.
- **One filled action per view.** Quick Add's Add One is filled; Add One on a print row is secondary; Clear Search is secondary.
- **No diagnostic carries card content.** `1740` and `1741` hold counts and field keys only.
- **Every group leaves the app valid.** The create answer and its adapter change in the same group (3), so no commit between groups breaks the app or `pnpm run frontend:check`.
- **The stack probes and the perf workload follow the routes.** `COLLECTION_BROWSER_PROBES` lists the two new routes, and the analytics workload reads the create's `data.id`.
- **Human approval required (T3).** A person reviews, before group 2 merges, the owned count route's rule that it counts only the caller's copies; and before group 3 merges: the undo route and its ownership rule (only the caller's copies, another owner's counted as missing, never named); the `UpdateCopiesSql` change and its invariant; and the catalog replacement case, where Undo removes a copy whose print was cleared.

## Risks / Trade-offs

- [The timestamps keep whole seconds] → `inserted_at` and `updated_at` are `timestamp(0)` (`CollectionShapeDdl.cs`), so an edit in the same second as the add would leave the two equal and Undo would delete the edited copy. Decision 4 closes this without a schema change: an update writes `updated_at` at least one second after `inserted_at`. The cost is that an edit made within a second of the add records an `updated_at` up to one second ahead of the clock; no representation shows `updated_at`.
- [Coordination with `response-compression`] → that change will compress `/app-api/collection/cards`; this change's list answer carries no echo of `q` (dropped at the coordinator's request on 12/8/2026), so requester-chosen text never sits beside private notes in a compressed answer. Whichever change lands second confirms that in review.
- [Undo after a catalog replacement] → a copy whose print was removed by a catalog import keeps `updated_at = inserted_at`, so Undo removes it. Intended (Decision 4).
- [Search reads the whole collection on every query] → Decision 1. The debounce keeps it to one read per pause; Home pays the same read today; a paged or SQL search is a later change.
- [Owned counts on every catalog page add a request] → one request per page (Decision 6), only for a signed-in user; the chip renders nothing while it waits, so the result list does not shift.
- [The collection chunk now loads on every catalog page] → the extras are two small components in their own chunks; the collection budget group (61,440 gzip bytes) and the initial budget hold them, and group 7 records both figures.
- [The notice key replaces an earlier Undo] → the owner adding two prints in a row can undo only the second from a notice; the first stays reachable by the collection page. Defaults For Owner To Confirm, 4.
- [A Quick Add log is lost on reload] → Decision 9; the copies are saved and appear on the collection page.
- [The `display_print_id` of a search result can be `null`] → the result extras render only when it is set, so a result with no display print shows no count. This happens only for a card whose prints are all filtered out, which the search already hides.
- [`docs/architecture.md`, `README.md`, and `docs/design/design-system.md` are shared with other changes] → this change edits whole bullets in the collection sections and the Action Notices rule; the branch merges `main` before the documents commit.
- [The browser create answer changed shape] → a tab loaded before this change is deployed, or before it is rolled back, reads a saved create as failed, and pressing again adds a second copy. Mitigation: reload open tabs after deploying or rolling back this change ([Collection States](../../../docs/operations/operations.md#collection-states)).
- [Undo is now offered in two places outside the deck canvas] → the guide's rule changes from a list of actions to the condition ("one call reverses the change exactly"), and "Deck Card Undo" is narrowed to deck actions.

## Open Questions

None. The five product choices were made by the owner on 12/8/2026.

## Defaults For Owner To Confirm

Smaller choices the plan makes, each with its alternative. The owner approved the plan on 12/8/2026 and kept all thirteen defaults as written.

1. **The create answer carries `print_copy_count`.** **Default:** the server counts the owner's copies of the print in the create's transaction, so the notice's "You now own {n}" is right even when another tab added copies. **Alternative:** the page reads the owned-counts route after the add; one more request, and the number can lag.
2. **"You now own {n}" counts the print, not the card.** **Default:** the print's copies, matching the count beside the button that was pressed. **Alternative:** every print of the card, matching the catalog list's chip.
3. **Undo decides "changed" by `updated_at = inserted_at`, with updates moved at least one second past the insert.** **Default:** no schema change (Decision 4). **Alternative:** a version column on `public.cards`, which is a shape manifest version 2 and a migration step.
4. **A second Add One replaces the first notice's Undo.** **Default:** one notice key, as the design guide's "one notice per action" asks. **Alternative:** a key per print, so up to three timed notices can each offer Undo; notices with Undo stay, so they would pile up.
5. **Quick Add's type-ahead text is not in the URL.** **Default:** the settings are, the text is not, so a reload starts with an empty box. **Alternative:** keep `text` in the URL too.
6. **Shift+Enter and Full Form open the catalog's add-print dialog for the chosen print, without the Finish and Condition settings.** **Default:** the dialog opens on the card's catalog page with the print's own defaults, because it reads no finish or condition from the URL (`/cards/new` drops `catalog_print_id` and starts a blank manual form, so it cannot serve here). **Alternative:** teach the dialog to read `finish` and `condition` from the URL, which adds two URL rules to the catalog detail context and changes `CatalogPrintAction.vue`.
7. **No product event for a search or for opening Quick Add.** **Default:** none; the add events already carry `quick_add`. **Alternative:** a `collection_searched` event, or `collection_add_context_selected` with a new `quick_add` context, each a server vocabulary change.
8. **Foil is refused in the page.** **Default:** when the print has no foil finish, the page says so and adds nothing. **Alternative:** fall back to the print default and say so in the log.
9. **Search text is capped at 200 code points.** **Default:** the catalog's limit. **Alternative:** 255, the notes column's limit.
10. **Quick Add's Finish offers Print Default and Foil only.** **Default:** the two the owner named; an etched-only print adds as etched under Print Default. **Alternative:** add Etched as a third choice.
11. **The featured print shows its count too.** **Default:** the agreed seam renders on the featured print, so its count and Add One sit beside the print action. **Alternative:** print rows only.
12. **Search matches are highlighted.** **Default:** marked in name, set code, and notes. **Alternative:** no highlight, which drops the helper and its test.
13. **The Added This Visit log lives in memory.** **Default:** a reload starts an empty log; the copies are saved. **Alternative:** keep the log in session storage, which the storage requirement would have to allow.

### Assumptions

- The catalog's set options (`catalogSetOptionsQuery`) list every set code a print can carry, so the Quick Add Set select can offer them all.
- `searchCatalogCards` with one set in `sets` answers results whose display print is in that set (`DisplayPrintProductRule.ChooseDisplayPrint`), so the type-ahead's option is a print of the chosen set.
- Review tiers follow the owner's convention: T3 for authentication and authorization, ownership rules, destructive writes, migrations, and CI; T2 for routes, data shape, exported signatures, event schemas, and concurrency; T1 for documents and copy. Groups 2 and 3 and the whole change are T3: group 2's owned count route adds an ownership rule (count only the caller's copies), and group 3's undo deletes rows under an ownership rule and changes an existing write.

## Review Record

| Stage | Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- | --- |
| Plan | 1 (12/8/2026) | Independent subagent plan reviewer | Eight material, five minor. Material: (1) the `meta.search.query` echo is BREACH's shape once response compression lands, and the new routes need classifying there; (2) the stack probe test pins every documented `/app-api/collection` operation; (3) the analytics perf workload reads the create's bare `id`; (4) the create answer and its adapter changed in different groups, leaving the app broken between them; (5) the test world decorates only by-type registrations; (6) "Whole-Group Deletion" and "Serialized Group Mutation" contradicted the undo; (7) the undo is a destructive ownership-scoped write and wants T3 with human approval, and catalog replacement's `ON DELETE SET NULL` was not addressed; (8) Enter on Quick Add could add an option from earlier text. Minor: swapped file names; missing test steps for `1741` on undo, the platform scenarios, and no event on opening Quick Add; no body limit on the undo; Quick Add failure text, log rows after a non-removing Undo, `added_copy_ids` order, highlight rule, and the `updated_at` invariant; four unlisted defaults | All applied. (1) Held pending the owner's answer on the response-compression plan: the echo stays, the frontend never reads it, the drop is a ready fallback in Risks, and the proposal names the classification hand-off. (2) The two probes join tasks 2.5 and 3.6 and the write set. (3) Task 3.1 and the write set. (4) New task 3.7 moves the create adapter and its callers into group 3. (5) Decision 2 and tasks 2.2 and 3.3. (6) Both MODIFIED in the `collection-management` delta. (7) Group 3 and the whole change are T3 with a human approval step; Decision 4, a scenario, and task 3.3 cover the catalog replacement case. (8) A Global Constraint and a task 8.1 case. Minors applied in the design, the deltas, and the tasks; defaults 10 to 13 added |
| Plan | 2 (12/8/2026) | Independent subagent plan reviewer | Two material, ten minor. Material: (1) task 5.4 expected the `collection-quick-add` section before group 8 adds the route, so `features.test.ts` would fail in groups 5 to 7; (2) Full Form and Shift+Enter pointed at `/cards/new?catalog_print_id=…`, whose URL rule drops the print and whose form starts blank. Minor: `Lowest` is `CollectionResizingProductRule.Lowest`; task 3.7 missed `productEvents.test.ts`'s bare-summary create mock; the in-memory host and doubles need the three new interfaces; `WithBodyLimit` is private; task 5.5 did not say how `routeViews.test.ts` changes; malformed JSON and a non-JSON body on the undo had no answer; option count, tile line, and singular status strings; the keyboard scenario pressed Down Arrow though the first option is active; `createCollectionCard` sat under Group 5; group 2's tier needed a reason | All applied. (1) The section case moved to task 8.1. (2) Both open the catalog's add-print dialog for the print (Global Constraints, the Quick Add Page requirement and a scenario, task 8.1, Default 6). Minors: references corrected; task 3.7 names the mock; tasks 2.2, 2.3, and 3.3 name the host parameters and stand-ins and which scenarios run in memory and which against PostgreSQL; task 3.3 makes `WithBodyLimit` internal and the write set covers it through `Features/Collection/**`; task 5.5 compares the shell's slots with `extensionLoaders`; malformed JSON and a non-JSON body answer `copy_ids` "is invalid"; the strings are set; the scenario drops Down Arrow; the adapter is under Group 3; Assumptions record why group 2 stays T2 |
| Plan | 3 (12/8/2026) | Independent subagent plan reviewer | Two material, seven minor, and a coordinator decision. Material: (1) the undo's route table and tasks named a `403` that request protection never answers (it answers `400` `antiforgery` and `409` `principal-changed`); (2) `scripts/perf/analytics/analytics-perf.test.mjs` mocks the browser create as a bare `{ id }`. Minor: the host method is `CollectionTransportTestHost.Create`; a new `CollectionListMeta` member could break the frontend fixtures at the end of group 2; the `Succeeded` snippet did not match the nested record; group 2 adds an ownership rule and belongs at T3; the tasks Status line; the Quick Add tile sends no add-context event; sorting must keep `q`. Coordinator decision: drop the `meta.search` echo, because response compression will compress the collection list | All applied. The echo is dropped: no `meta.search`, `CollectionSearchMeta`, or `SearchQuery`; the spec sentence and scenario clause are gone and the requirement says the answer never echoes `q`; the Risks rows and the proposal bullet about classifying routes are replaced by one coordination line. (1) The route table, Exact Undo, and task 3.3 name `400` `antiforgery` and `409` `principal-changed` and the create route's description. (2) The test file joins the write set and task 3.1, with `node --test` as evidence. Minors: task 2.2 names `Create` and its default stand-ins; `CollectionListMeta` gains nothing; the snippet shows the nested record; group 2 is T3 with human approval; the Status line covers rounds 1 to 3; task 8.1 checks the tile sends no event; a URL rule and a task 6.1 case keep `q` across a sort change |
| Plan | 4 (12/8/2026) | Independent subagent plan reviewer | None material; seven minor: the architecture document's product events bullet; two backend suites that read the bare create answer, and the in-memory doubles' identifiers; the new routes' route group; the zero-removal undo's path through the runner and the two foreign-key answers; `CollectionOwnedCountsResult` undefined; `addOne.ts` mixed saving with notices; four shell tests that would meet an unhandled owned-counts read | All applied: task 9.2; task 3.1 names `CollectionRoundTripSuite.cs` and `CollectionIdorSuite.cs` and the doubles; tasks 2.3 and 3.3 map a second group at `/app-api/collection`; Decision 5 and task 3.3; the result type under Group 2 Produces; `addOneCopy` returns an outcome and each caller words it (Interfaces, tasks 7.2 and 8.1); a shared default handler in `collectionFixtures.ts`, the four test files in the write set, and task 7.4. No further material findings. |
| Whole change, T3 | 1 (12/8/2026) | Six independent subagent reviewers, Full Layered Pass, at `ea693f5c` | None material from any reviewer, so no verifier ran. Minor: a queued Quick Add read Finish and Condition when it saved, not at its press (6 of 6); a tab open across a deploy or rollback misreads the reshaped create answer (6 of 6); stale Status lines and task 1.4 unticked (6 of 6); a failed owned-count read hid counts for 30 seconds (1 of 6); the search field's `maxlength` counts UTF-16 code units (1 of 6); the OpenAPI `copy_ids` schema omits the uuid format and the 1 to 5000 bounds (1 of 6) | `6433d5f7` fixed the first four; the last two were accepted without change (Group 8 Build Record). `pnpm validate` passed on `6433d5f7` (9m22s, every lane). Verdict: human approval required, for the undo route, the owned-count ownership rule, the `UpdateCopiesSql` `updated_at` expression, and the widened browser create answer |
| Whole change, T3 | 2 (12/8/2026) | Independent subagent, confirmation pass over `ea693f5c..6433d5f7` | None; all six findings fixed or recorded. No further material findings | None |

## Build Record

Human approval (T3), 12/8/2026: the owner approved, on a decisions page, the owned count route's ownership rule, the exact undo route and its ownership rule, the `updated_at` invariant in `UpdateCopiesSql`, and Undo removing a copy whose print a catalog replacement cleared. Groups 2 and 3 then merged into the build branch.

### Group 2: Backend Lookup Reads (12/8/2026)

- Integration tests, run under Microsoft.Testing.Platform with `--filter-namespace` and `--filter-class` against testcontainers PostgreSQL 16 (task 2.6 first named a VSTest `--filter` command in the validate stack, which this runner does not take): the `Grimoire.Server.IntegrationTests.Collection*`, `Catalog*`, and `OpenApi*` namespaces ran 2251 tests, 2244 passed, 6 skipped, and 1 OpenAPI case failed on a stale build; after a rebuild the `OpenApi*` namespace passed 42 of 42. `DiagnosticEventRegistryTests` and `ResponseCompressionTests` passed 43 of 43.
- `dotnet test tests/Grimoire.Server.Tests`: 445 of 445 passed.
- `node --test scripts/stack/checks/collection.test.mjs`: 8 of 8 passed.
- `pnpm contract:regenerate` changed `grimoire.json` and `schema.ts` only; `grimoire-public.json` is unchanged.
- `pnpm run frontend:check`, `pnpm check:naming`, and `pnpm check:write-set` pass.
- Review rerun on 0ff851a4 (12/8/2026): 567 of 567 passed in the `Collection*`, `OpenApi*`, `Catalog.CollectionSupport`, and `Catalog.Composition` namespaces, and 80 of 80 in the targeted classes.
- Review fixes (12/8/2026): the in-memory world registers its search double, which now matches set codes; the print order case runs the count on connections that may not sort, so PostgreSQL groups by hash, and it fails with the reader's print `OrderBy` removed; a route case shows another owner's copies count zero for the signed-in owner. The `Collection*` namespace then passed 519 of 519.
- The owned count service probes the collection state itself, as `CollectionOwnedCopyCounts` does, so its `Unavailable` case has a source; the route's gate probes first, so a request probes twice.

### Group 3: Backend Create Identifiers And Exact Undo (12/8/2026)

- Each step failed first. 3.1: 3 in-memory and 7 PostgreSQL cases failed on the bare create answer, `analytics-perf.test.mjs` failed on the bare `{ id }` mocks, and 2 frontend cases failed on the old create shape. 3.2: the same-second update and the shared-expression guard failed. 3.3 and 3.4: 39 of 108 cases failed against a stub undo and the unmapped route, both race cases included. 3.5: the registry test did not compile without `CollectionAddUndone`. 3.6: `collection.test.mjs` failed 1 of 8 once the document named the undo route and the probe list did not.
- Integration tests, run under Microsoft.Testing.Platform against testcontainers PostgreSQL 16, one run per filter kind: `--filter-namespace` for `Grimoire.Server.IntegrationTests.Collection*`, `OpenApi*`, `Catalog.CollectionSupport`, and `Catalog.Composition` passed 615 of 615; `--filter-class` for `DiagnosticEventRegistryTests` and `ResponseCompressionTests` passed 43 of 43. The undo's two `400` shapes (validation and antiforgery) share one `anyOf` schema, which the top-level conformance helper cannot read, so those cases check the documented problem types instead.
- `dotnet test tests/Grimoire.Server.Tests`: 444 of 445 passed. `GameRulesReferenceBoundaryTests.SignatureRuleReportsExactlyTheProbeViolations` fails because the signature rule now also reports the `CatalogAsyncGameRulesConsumer` probe. Nothing in this branch touches the game rules, Catalog outside `CollectionSupport`, or the unit test project; group 2 recorded 445 of 445.
- `node --test scripts/perf/analytics/analytics-perf.test.mjs`: 34 of 34. `node --test scripts/stack/checks/collection.test.mjs`: 8 of 8. `pnpm test:scripts`: 556 of 556.
- `pnpm contract:regenerate` changed `grimoire.json` and `schema.ts` only; `grimoire-public.json` is unchanged.
- `pnpm run frontend:check` (71 files, 2146 tests), `dotnet format --verify-no-changes` on the touched folders, `pnpm check:naming`, and `pnpm check:write-set` pass.
- The observer rule (a delete only when at least one copy is removed) is tested against PostgreSQL, where the real runner decides it, rather than in memory. `InMemoryCollectionServices` does not implement `ICollectionAddUndo`; the in-memory host registers `RecordingCollectionAddUndo`.
- `CollectionImportEndpoints.PayloadTooLarge` is `internal` beside `WithBodyLimit`, because TestServer does not enforce the request size limit and the undo reads its body through `CollectionImportBodies.ReadAsync`, which answers the `413` itself.
- T3 review fixes (12/8/2026), after a review with no material findings: `CountEachListedIdentifierOnce` asserts every 1740 count (requested 4, removed 1, changed 1, missing 2) and fails when `changedCopies` and `missingCopies` are swapped; a new guard, `TheCollectionNeverWritesCopiesThroughEfCoreChangeTracking`, fails if any file under `Features/Collection` calls `ExecuteUpdate`, `ExecuteUpdateAsync`, `SaveChanges`, or `SaveChangesAsync`, and failed against a planted `SaveChangesAsync` call (there are none today, so it is not scoped further). Both mutations were reverted. The 1740 row above says `requestedCopies` counts distinct identifiers. `CollectionLookupPostgreSqlTests` and `CollectionLookupTransportTests` then passed 82 of 82 (`--filter-class`, testcontainers PostgreSQL 16), and `pnpm check:naming` and `pnpm check:write-set` pass.

### Group 4: Product Events (12/8/2026)

- Each step failed first. 4.1: 12 rule cases and 4 PostgreSQL route cases failed on the unknown `quick_add` surface, `add_one` save mode, and `collection_add_undone` event. 4.2: `AnalyticsProductEventRecordedLogsEveryAcceptedEventAndSurface`, which logs every event and surface the rule accepts and expects each as itself, read `eventName=unknown` for `collection_add_undone`. 4.3: `vue-tsc` refused the new `ProductEvent` members in `productEvents.test.ts`, and the admin case read "Collection interaction" and no surface label.
- Integration tests, run under Microsoft.Testing.Platform against testcontainers PostgreSQL 16: `--filter-class` for `AnalyticsProductEventRuleTests`, `ProductEventHttpPostgreSqlTests`, and `DiagnosticEventRegistryTests` passed 159 of 159. `--filter-namespace Grimoire.Server.IntegrationTests.Diagnostics*` passed 64 of 64. `--filter-namespace Grimoire.Server.IntegrationTests.Analytics*` passed 346 of 347: `AnalyticsActivationPostgreSqlTests.EachBrowserCollectionWriteCapturesTheOwnersSnapshot` reads `id` at the root of the browser create answer, which group 3 moved under `data`. Group 3's evidence ran only the `Collection*`, `OpenApi*`, and `Catalog.*` namespaces, so it was not seen. Once the coordinator added the file to the write set's `shared` list and merged `main` into the branch, the test reads the id from `data`. No other test outside `Collection/` reads the create answer (`ResponseCompressionTests` only sends a GET). Then one run of `dotnet test --project tests/Grimoire.Server.IntegrationTests --filter-namespace "Grimoire.Server.IntegrationTests.Analytics*" --filter-namespace "Grimoire.Server.IntegrationTests.Collection*"` passed 914 of 914.
- `dotnet test tests/Grimoire.Server.Tests`: 444 of 445; `GameRulesReferenceBoundaryTests.SignatureRuleReportsExactlyTheProbeViolations` fails as recorded under group 3.
- `pnpm --filter @grimoire/frontend exec vitest run src/api src/features/admin`: 363 of 363. `pnpm run frontend:check` (71 files, 2148 tests) passes; the contracts did not change, so nothing was regenerated.
- `dotnet format --verify-no-changes` on the touched files, `pnpm check:naming`, and `pnpm check:write-set` pass.
- `AnalyticsEventTransportModels.cs`, now in the write set's `shared` list, documents `eventName` as "One of the six vocabulary events". No other comment, test, or document under `src`, `tests`, `scripts`, `docs`, or `README.md` counts the events.

### Group 5: Contracts, Adapter, And Extension Seams (12/8/2026)

- Each step failed first. 5.1: 5 adapter cases failed on the missing `q`, `getCollectionOwnedCounts`, and `undoCollectionAdd`. 5.2: 3 key cases failed. 5.3: 2 cases failed on the missing `q` and Quick Add normalizers. 5.4: 5 of 6 extension cases failed on the missing `featureExtensionSlots`, `collectExtensions`, and extension checks. 5.5: the shell source case failed with no extension slot provided. 5.6: the three provider cases (result extras, print extras, card actions) failed against the unchanged views; the no-provider cases passed before and after.
- `pnpm --filter @grimoire/frontend exec vitest run src/app src/shared src/api`: 49 files, 1775 of 1775 passed.
- `pnpm run frontend:check` passes (71 files, 2170 tests). Initial JavaScript: 77116 of 256000 bytes gzip; the collection group: 25716 of 61440.
- `pnpm check:naming` and `pnpm check:write-set` pass.
- The four seams are built as Group 5 Produces states them. `app/features.ts` also exports `collectExtensions(collected)`, which builds `extensionLoaders` and lets the tests collect synthetic manifests.
- The view cases fill the slots through an app-level `provide` around a bare `RouterView`, because the shell provides only what manifests declare and no manifest fills a slot in this group; `routeViews.test.ts` checks the shell's wiring from its source, key by slot.
- Print extras render as siblings of each print row inside its list item, with no wrapper. Result extras sit in one `.result-extras` element, positioned above the card link's overlay so an extra takes its own clicks, rendered only when the slot holds a component and the result has a display print.
- `/cards` now keeps a trimmed `q` in its address (5.3); the list view sends it, and carries it across a sort change, from group 6. The set setting's "letters or digits" is read as ASCII `A`–`Z` and `0`–`9`, the shape of every catalog set code.
- Review fixes (12/8/2026), after a review with no material findings: `.result-extras` takes no pointer events itself while each extra does, so a click between extras still opens the card, and an empty strip is hidden (`:empty` ignores Vue's comment nodes), so it adds no gap. A style case in `catalog.test.ts` reads those three rules and failed before them; two cases cover a print-extras provider on the special-print row and the featured print on the print route. `pnpm run frontend:check` then passed (71 files, 2173 tests; initial JavaScript 77115 of 256000 bytes gzip), and `pnpm check:naming` and `pnpm check:write-set` pass.

### Group 6: Collection Search UI (12/8/2026)

- Each step failed first. 6.1: `searchHighlight.test.ts` failed to load without the helper, and 14 of 15 cases in `src/app/collectionLookup.test.ts` failed against the unchanged list view; the fifteenth, an empty collection keeping its empty state under `q`, held before and after and guards that rule.
- `pnpm --filter @grimoire/frontend exec vitest run src/app/collectionLookup.test.ts src/features/collection/searchHighlight.test.ts`: 21 of 21 passed.
- `pnpm run frontend:check` passes (73 files, 2197 tests). Initial JavaScript: 77126 of 256000 bytes gzip; the collection group: 26848 of 61440.
- 6.2: `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test collection-lookup`, which ran the whole browser suite against its own disposable stack: 969 passed, 13 skipped, none failed; the new journey passed in both viewport projects. The journey was written after the view, so it was not seen failing.
- `pnpm check:naming` and `pnpm check:write-set` pass.
- The field sits under the page header, above the status line, and is hidden only while a problem shows or when the collection is empty and unsearched. A search over 200 code points shows only the field, marked invalid and described by the status line, and sends no request. The No Matching Cards panel holds its heading and Clear Search only, because the strings list no sentence for it; the status line says what matched.
- Clearing the field removes `q` at once rather than after the debounce. Changing the sort carries the field's text, so a search typed but not yet written goes with the new order.
- Marks come from `HighlightedText.vue`, a render function, so no template whitespace lands between runs and every run is an escaped text node. The set code is marked on its own; the collector number never is, because the server does not match it.
- Review fixes (12/8/2026), after a review with one material finding: a mark now uses the filled-button pair, `--accent` behind `--on-accent`. Against `--surface`, `--accent` reaches 6.30:1 (light) and 8.46:1 (dark), and the text on it 6.30:1 and 9.26:1, where `--surface-raised` reached 1.21:1 and 1.11:1. In forced colours it takes the system `Mark` and `MarkText`. The No Cards Yet panel now follows the whole collection's stats, and a kept previous answer never shows No Matching Cards, so clearing a search shows the dimmed list while the unsearched list loads. Two `collection.test.ts` mocks that answered an empty list with stats of three groups now count their groups, as the server does. New cases: the mark's style and its forced-colours rule, and No Cards Yet never showing after Clear Search while the fetch waits, which all failed first; the debounce under fake timers (no replace at 299 ms, one at 300 ms), and text typed inside the debounce carried into a sort change with no later replace, which passed before and after and guard behaviour that was already right. `vitest run src/app/collectionLookup.test.ts src/app/collection.test.ts src/features/collection src/app/home.test.ts` passed 131 of 131; `pnpm run frontend:check` passed (73 files, 2201 tests; initial JavaScript 77131 of 256000 bytes gzip, the collection group 26835 of 61440); `pnpm check:naming` and `pnpm check:write-set` pass.

### Group 7: Owned Counts And Add One In The Catalog (12/8/2026)

- Each step failed first. 7.1: `ownedCounts.test.ts` and `addOne.test.ts` failed to load without their modules. 7.2: the 16 new cases in `src/app/collectionLookup.test.ts` failed against the unchanged manifest; the new shell case in `src/app/catalog.test.ts` failed with no provider, and the no-provider case failed once the shell filled the slots.
- `pnpm --filter @grimoire/frontend exec vitest run src/features/collection/ownedCounts.test.ts src/features/collection/addOne.test.ts`: 20 of 20. `vitest run src/app/collectionLookup.test.ts src/app/catalog.test.ts`: 97 of 97.
- 7.4: `ownedCountsHandler()` in `src/app/collectionFixtures.ts` joins the handler lists of `identities`, `antiforgeryRotation`, `session`, `rulesSupport`, and `catalog` (and `features/collection/productEvents.test.ts`, which renders catalog pages too). The four shell suites passed before and after (157 of 157): none reaches the read today, because their catalog lists answer no result with a display print and their sessions carry no user id, so the counts stay disabled; the handler guards the next case that does.
- `pnpm run frontend:check` passes (75 files, 2247 tests). Initial JavaScript: 77499 of 256000 bytes gzip; the collection group: 30267 of 61440 (26835 after group 6). The extras load in their own chunks: on a catalog list page `CatalogOwnedChip` (293 bytes gzip) and `ownedCounts` (922), and on a detail page `CatalogPrintOwnership` (1738) with the shared `formState` and `productEvents` chunks.
- Catalog route requests: a list page sends its search and one owned-counts request naming every result with a display print (19 in the 20-result case); a detail page sends one owned-counts request for its Oracle card and one more prints read, the collection extras' own under `['collection', 'catalog-prints', oracleCardId]` (Decision 8), so `catalog.test.ts`'s direct-load case now counts two prints reads.
- `pnpm check:naming` and `pnpm check:write-set` pass.
- 7.3: `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test catalog-journeys collection-lookup collection-analytics`, which ran the whole browser suite against its own disposable stack: 975 passed, 13 skipped, none failed. The new journeys passed in both viewport projects: counts on a search page and a detail page for the seeded fixture owner, one owned-counts request each, with the held count opening the collection search (`catalog-journeys.e2e.ts`); Add One then Undo, and Add One, an edit in a second page, then Undo keeping the copy (`collection-lookup.e2e.ts`); and `collection_card_created` with `add_one` then `collection_add_undone` on `catalog_show` (`collection-analytics.e2e.ts`). The journeys were written after the code; the first run failed one count, which read the Add One buttons by role and so missed the three inside the closed art and memorabilia disclosure, and now counts the elements. `e2e/support/collection.ts` needed nothing: the fixture owner already holds Lightning Bolt TLE #32, and the writing journeys sign in fresh users.
- Interface delta: `addOne.ts` exports `useAddOne()`, a composable answering `{ addOneCopy, undoAdd }` with the signatures and outcomes of Groups 6, 7, And 8 Consume, because refreshing the collection reads needs the page's query client. `AddOneSettings` is `{ finish: 'foil' | null; condition; acquisitionContext? }`, and `AddedEntry` holds the print as `PrintSummary` (`formState.ts`). `ownedCounts.ts` also exports `ownedCountsQuery(owner, oracleCardId)`, for a view that reads several cards' counts at once (Quick Add's options), and `printCopies(entry, printId)`. `useOwnedCounts(oracleCardId)` answers the entry, or `null` while unknown.
- The held count's link is built by the router, which writes the space in `Lightning Bolt` as `+` (`/cards?q=Lightning+Bolt`), as the collection search's own address does; the "Show counts on catalog results" scenario now names that URL.
- The missing Undo answer ("is no longer in your collection") is a success notice; the changed and error answers are failures, as the Catalog Strings mark them. Every Undo answer replaces the notice under `collection-add-one`, with no action. Add failures raise keyless failure notices, so an earlier Add One's Undo stays.
- The slot renders nothing until both the count and the print's set and number are known; Add One shows only beside a known count. Both components share `OwnedCount.vue` for the count.
- The no-provider case in `catalog.test.ts` now mounts the catalog views without the shell, which fills the slots from the collection manifest, and checks the featured panel holds no print action either.
- Review fixes (12/8/2026), after a T2 review with no material findings: an Undo answer replaces its own add's notice under `collection-add-one` only while that notice still shows; when a newer Add One replaced it during the Undo, the answer shows with no key, so the newer Undo stays. A new case in `collectionLookup.test.ts` holds the undo, presses Add One on a second row, then releases it, and failed first (the removal replaced the second add's notice). The `vue-frontend-application` delta now says the "no longer in your collection" answer is a success, as the Catalog Strings table does, and its scenario names `/cards?q=Lightning+Bolt`; Groups 6, 7, And 8 Consume shows `useAddOne()`, the settings, `AddedEntry`, and the `ownedCounts.ts` exports. `vitest run src/app/collectionLookup.test.ts src/app/catalog.test.ts src/features/collection` passed 156 of 156; `pnpm run frontend:check` passed (75 files, 2248 tests; initial JavaScript 77506 of 256000 bytes gzip, the collection group 30301 of 61440); `pnpm exec openspec validate collection-lookup-quick-add --strict`, `pnpm check:naming`, and `pnpm check:write-set` pass.

### Group 8: Quick Add Page (12/8/2026)

- Each step failed first. 8.1: `src/app/quickAdd.test.ts` failed to load on the unknown `collection-quick-add` route, and the sections case in `features.test.ts` failed without it. After the route, the tile, and `CollectionQuickAddView.vue`, `vitest run src/app/quickAdd.test.ts src/app/features.test.ts` passed 49 of 49 (25 Quick Add cases). `collection.test.ts`'s add-tile case now lists `/cards/quick-add` before `/cards/import`.
- `pnpm run frontend:check` passes (76 files, 2274 tests). Initial JavaScript: 77785 of 256000 bytes gzip; the collection group: 36307 of 61440 (30301 after group 7), of which `CollectionQuickAddView` is 5.58 kB gzip.
- The tile sits after Manual add and before Import. It is a plain link and calls nothing on press, so it sends no `collection_add_context_selected`.
- The combobox follows the ARIA combobox pattern with a listbox under the field (not a floating popup): the input carries `role="combobox"`, `aria-autocomplete="list"`, `aria-controls`, `aria-expanded` (true while options show), and `aria-activedescendant`; options are never focused, and a pointer press on one makes it active and keeps focus in the field. Right Arrow lists other prints only when the caret is at the end of the text, so it still moves the caret elsewhere. Escape leaves Other Prints for the card that opened them.
- A new text drops the earlier options at once, so no option from earlier text is ever active. Enter with no active option, while the current text's search is pending or still in its debounce, starts the search, waits, and adds the first option only if the text has not changed meanwhile.
- "{n} copies added" counts the log rows whose copy is still in the collection: an added row and a "Kept" row count, a "Removed" or "Already removed" row does not. The strings leave this open; counting what the visit still holds keeps the summary true after an Undo.
- A failed catalog search first showed no options and no message (superseded by the review fixes below).
- The Other Prints list shows `{name} · {SET} #{number}` per print with no count, because the strings give the owned count for card options only.
- Setting changes write the URL by replace, like the collection search, so settings add no history.
- 8.2 and 8.3: `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test collection-lookup collection-lookup-accessibility`, which ran the whole browser suite against its own disposable stack. The journeys were written after the view, so they were not seen failing for a missing page. The first run failed 4: the journey's option pattern expected one space where the option renders two (fixed in the test), and at 390 pixels the Quick Add row overflowed to 490 pixels, because the Set select took the width of its longest set name; the settings' selects now fill their field and may shrink (`width: 100%`, `min-width: 0`). The second run: 985 passed, 13 skipped, none failed.
- 8.2, in `collection-lookup.e2e.ts`: a fresh user tabs to the Quick Add tile, sets Foil by arrow key, Light Played and SLD, adds Sol Ring, Dark Ritual, and Swords to Plowshares by typing and Enter, undoes the Dark Ritual row by Tab and Enter (focus returns to Card Name, two copies left), and a reload keeps the three settings with an empty log; the collection then lists the two kept groups. The Undo comes before the reload because the log does not survive one.
- 8.3, in the new `collection-lookup-accessibility.e2e.ts`, light and dark at both viewport projects, through `expectAxeClean` and `expectNoHorizontalOverflow`: `/cards?q=bolt` and a search with no match, and `/catalog/mtg/cards?q=bolt` with counts, as the seeded fixture owner; a catalog detail page with counts and an Add One notice, and Quick Add with an open listbox and one log row, as a fresh user.
- 8.4: `pnpm run frontend:check` passes after the fix (76 files, 2274 tests). Initial JavaScript: 77781 of 256000 bytes gzip; the collection group: 36294 of 61440. `pnpm check:naming` and `pnpm check:write-set` pass.
- Review fixes (12/8/2026), after a T2 review with two material and three minor findings:
  - Enter during a save is no longer dropped. Each Enter or Add One takes its target when pressed (the active option's print, or the current text's pending, debouncing, or failed search, started at once) and joins an in-order queue. A search target still adds its first option only if its text is current. A successful add selects the field's text only if the field still reads what it did at the press. The Quick Add Add One no longer sets `aria-disabled`, because a press while saving now queues.
  - A failed card search shows "The card search failed. Press Enter to try again." in `#quick-add-results`, the field's own `role="status"` region, which speaks it. Enter on it searches the text again with a new request and adds the first option. The string is in the Quick Add Strings table.
  - A failed Undo shows its error string in the page's status line, which speaks it, in place of `announce()`, so it is not spoken twice. The row keeps its Undo and focus stays on it.
  - The 8.2 journey sets Condition and Set by typing into the focused select, not `selectOption`.
  - Each step failed first, except one. Four new or changed cases in `quickAdd.test.ts` failed against the old view: an Enter during a held create (one create, not two), text typed during a save left selected, a failed search with no message and no retry, and a failed Undo with an empty status line. A fifth case, Right Arrow, Down Arrow, then Enter creating M10 #146★, passed before and after and guards behaviour that was already right. `vitest run src/app/quickAdd.test.ts` then passed 27 of 27.
  - Evidence: `pnpm run frontend:check` passes (76 files, 2278 tests; initial JavaScript 77794 of 256000 bytes gzip, the collection group 36469 of 61440). `release:prepare`, then `playwright test collection-lookup collection-lookup-accessibility` on its own disposable stack: 985 passed, 13 skipped, none failed, with the keyboard journey (selects set by typing) and the four write rows passing in both viewport projects. `pnpm exec openspec validate collection-lookup-quick-add --strict`, `pnpm check:naming`, and `pnpm check:write-set` pass.
- Confirmation fixes (12/8/2026), after the review's confirmation pass found one material issue and one nit: a held Enter's repeats (`event.repeat`) are ignored, so holding the key no longer queues an add per repeat; an Undo clears the status line when it starts, so a second identical failure is spoken again. Two new cases in `quickAdd.test.ts` failed first (two repeated presses created copies; the status line kept the first failure while the second Undo was in flight). `vitest run src/app/quickAdd.test.ts` passed 29 of 29; `pnpm run frontend:check` passed (76 files, 2280 tests; initial JavaScript 77786 of 256000 bytes gzip, the collection group 36465 of 61440); `pnpm check:naming` and `pnpm check:write-set` pass. The browser suite was not rerun for this; the gate runs it.
- Whole-change review fixes (12/8/2026), after a T3 review of the whole branch with no material and five minor findings:
  - A queued add saves with the finish and condition set when its Enter or Add One was pressed, not those set when it runs. A new case in `quickAdd.test.ts` failed first: with a create held, Enter on a second card, then Foil and Light Played, saved the second card as Foil and refused it.
  - A failed owned-count read is stale at once (`staleTime` 0 for a failed outcome, 30 seconds otherwise), so the next page or row that asks reads it again; until then the count stays unknown and nothing reads "Not Owned". The new case in `ownedCounts.test.ts` failed first (a second ask after a failure sent no request), and the 30-second case now checks the behaviour with a moved clock instead of the option's value.
  - Two findings accepted without change. The search field's `maxlength` counts UTF-16 code units, so text with astral characters stops short of 200 code points; the server stays authoritative, and card text is not expected to hold astral characters. The OpenAPI `copy_ids` schema omits the uuid format and the 1 to 5,000 bounds; the route enforces both, and describing them is a follow-up.
  - The Risks row for the create answer's shape, its line in Collection States in `docs/operations/operations.md`, the task 1.4 tick, and the Status lines.

### Group 9: Documents (12/8/2026)

- `main` had nothing the build branch lacked, so the merge before the documents commit (task 9.2) was a no-op.
- `docs/design/design-system.md`: Action Notices offers Undo for a deck removal, a deck copies change, and an Add One; Known Gaps lists the three undoable changes and adds a collection add from the card form or the add-print dialog to those that cannot be undone, and says a second catalog Add One replaces the first one's Undo while Quick Add's log keeps one per row. Component Conventions gains Owned Counts, Comboboxes (Quick Add's Card Name field, its keys, and its Add One queueing presses instead of setting `aria-disabled`), and the search match's filled-button pair under Entry Controls.
- `README.md`: the Collection row names the search, owned counts, Add One with Undo, and Quick Add.
- `docs/architecture.md`: Collection Routes gains `q`, the create answer, and a row for the owned count and undo routes, with Search, Owned Counts, and Create Answer And Exact Undo bullets and the undo's body limit; Collection Mutations And Concurrency runs the undo through the runner; Browser App names `/cards/quick-add` and the three array slots; Platform Shape names `Internal/CollectionSupport`, `ICollectionCatalogOraclePrints`, the reads and the undo in their areas, and the manifests' `extensions`; the Product events bullet names `collection_add_undone`, the surface `quick_add`, and the save mode `add_one`.
- `docs/operations/operations.md`: a `1740`, `1741` row, kind `undo_add` on `1713` and `1714`, and the two new routes in Collection States, where Quick Add has no in-place unavailable state and the counts show nothing.
- Each statement was checked against the code on the build branch. No other current document named the old facts: a search for the closed vocabulary, Undo, the collection routes, and the catalog slots found nothing else to correct. `docs/development/development.md` lists no collection lookup checks and is outside the write set, so it is unchanged.
- `pnpm run check:docs`, `pnpm check:naming`, `pnpm --filter @grimoire/frontend exec vitest run src/app/designSystemGuide.test.ts` (77 of 77), `pnpm exec openspec validate collection-lookup-quick-add --strict`, `pnpm run check:openspec`, `git diff --check`, and `pnpm check:write-set` pass.
- Review fixes (12/8/2026), after a T1 review with one material and three minor findings: Collection States in `docs/operations/operations.md` now says owned counts and Add One on the catalog pages show nothing while the collection is unavailable (`CatalogPrintOwnership.vue` renders only once the count is known), and that Quick Add, or an Add One pressed just before, says the card was not added; the design guide's Owned Counts says the Add One shows only with a known count, and the search match moves out of Entry Controls into its own Search Matches section naming `HighlightedText.vue`, where it is scoped; the architecture's undo bullet says duplicates count toward the 5,000 limit (`BindCopyIds` checks the array length) and once in the answer. `pnpm run check:docs`, the `designSystemGuide.test.ts` vitest, `pnpm check:naming`, `git diff --check`, and `pnpm check:write-set` pass.
