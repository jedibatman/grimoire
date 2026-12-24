## Context

Facts below were read from the code at `64da266b` and from read-only queries on 12/24/2026.

- **The list is whole and in memory.** `CollectionReadServices.ReadListAsync` reads every group of the owner, values each through `ICatalogPrintLookup.GetValuationInputsAsync`, orders them, then narrows by `q`. `GET /app-api/collection/cards` is used only by this website: the collection list and Home. `/api/v1/cards` is a separate, public answer.
- **The collection reaches the catalog only through published contracts,** never by joining its tables. No contract gives a print's picture or rarity, or a card's colors or types, to the collection.
- **The catalog's filter rules** are in `CatalogSearchSql.cs`: colors read `color_identity` and types the type line, both from the Oracle card's payload.
- **The list page** (`CollectionListView.vue`, 893 lines) holds the search, sort, tiles, add tiles, analytics panel, rows, delete, and the return from a card page. `listReturn.ts` remembers the place in memory.
- **The card page** has no picture and no delete.
- **The numbers.** 11,718 copies, all with a print and a picture; 5,552 groups; 4,528 printings, 1,024 of them in two groups; 3,958 different cards, 469 of them in more than one printing; 127 sets.
- **The costs.** Reading picture, rarity, and set for all 4,528 prints took 37 to 113 ms in the database. Reading colors and types from the payloads as well took 241 to 600 ms. An answer of 4,528 entries is about 2.7 MB, 0.5 MB compressed with gzip, which is close to today's.

## Goals / Non-Goals

**Goals:** the owner recognizes cards by their pictures; a printing appears once; any part of the collection can be reached by filter; a number of dollars is never ambiguous; nothing on the list deletes.

**Non-Goals:** the proposal's Not In Scope list. The pencil opens today's edit form; the count editor of the next piece will take its place, so nothing here adds structure for it.

## Global Constraints

### Values

| Name | Value |
| --- | --- |
| Entries shown at first, and added each time | 120 |
| Distance from the end that adds more | one viewport height (`rootMargin: '100% 0px'`) |
| Local Storage key | `grimoire:collection-view` |
| Its values | `printings-list`, `cards-grid`, `cards-list`; absent means `printings-grid`; any other value counts as absent |
| Route parameter `by` | `printing` (default, never sent) or `card` |
| Filter parameters sent to the route and kept in the address | `sets[]`, `rarities[]`, `colors[]`, `types[]`, `finishes[]` |
| Address value case | sets and colors upper, the rest lower |
| Known colors | `W`, `U`, `B`, `R`, `G`, `C` |
| Known finishes | `nonfoil`, `foil`, `etched`, `unknown` |
| Types offered | Creature, Instant, Sorcery, Artifact, Enchantment, Planeswalker, Land, Battle |
| Rarities offered | common, uncommon, rare, mythic, special, bonus |
| Limits per filter | 100 values, 64 code points each |
| Filter delay | 300 ms, as the catalog list |
| Picture | the print's `image_uri` through `safeHttpsUrl`, `loading="lazy"`, `decoding="async"`, `referrerpolicy="no-referrer"`, 488 by 680 |
| Columns | `repeat(auto-fill, minmax(clamp(6.5rem, 12vw, 11rem), 1fr))`: 2 at 320, 3 at 390, 6 at 1440. Adjust the numbers if the page's padding makes a width miss; the counts at 390 and 1440 are the requirement |

### Strings

`{unit}` is "printing" or "card" with its plural, by the chosen view. Counts go through `formatCount`.

| Where | Text |
| --- | --- |
| Totals | `{n} copies · {n} different cards · {value}`; `1 copy`, `1 different card`; no value when nothing is priced |
| Prices line, stale or missing | what `valueCaption` in `presentation.ts` gives today, unchanged; no line when prices are fresh |
| Switches, accessible names | `Show` with `Printings` and `Cards`; `Layout` with `Grid` and `List` |
| Order | label `Order`, options `Name` and `Highest Value` |
| Status line | as "Collection List Search" gives |
| Value, one copy | `$1,553.93` |
| Value, more copies | `$583.32 total` |
| No copy priced | `No price` |
| Some copies unpriced | the value, then `{n} not priced` |
| Finishes, one kind | `Nonfoil`, `Foil`, `Etched`, `Finish not set` |
| Finishes, several | `2 nonfoil · 1 foil`, in the order nonfoil, foil, etched, `{n} not set` |
| Several printings in one entry | `{n} printings` in place of the set and number |
| Entry link, accessible name | `{name}, {SET} {number}`; `{name}, {n} printings` |
| The same with no set or no number | the parts it has: `{name}, {SET}`, `{name}, {number}`, or `{name}` |
| Pencil, accessible name | `Edit {name}`, described by the entry's set and number |
| Mark on a card added by hand | `Manual`, after the set and number |
| Parts | `Showing {n} of {total}.` and the button `Show More` |
| Filters button | `Filters`; with some active, `Filters, {n} active` as its accessible name |
| Dialog hint | `Changes apply as you choose them. A card must have every color you choose.` |
| Dialog groups | `Color`, `Type`, `Set`, `Rarity`, `Finish` |
| Colors | the card's own mana symbol, then `White`, `Blue`, `Black`, `Red`, `Green`, or `Colorless` |
| Set search | label `Find A Set`; with no result `No set matches “{text}”.` |
| Chips | the value's label (a set's name), accessible name `Remove filter: {label}`; then `Clear Filters` |
| Dialog closing button | `Show {n} {unit}`, or `Done` while loading or with no match |
| No match | heading `No Matching Cards`, buttons `Clear Search` and `Clear Filters` |
| Add menu | `Quick Add` / `Type a name and press Enter.`; `Single Card` / `Find it in the catalog.`; `Pack` / `Choose the set, then its cards.`; `By Hand` / `For other games, or a card the catalog does not have.`; `Import And Export` / `ManaBox file or Grimoire backup.` |
| Empty collection | heading and first sentence as today; then `Use Add to put in your first card, or bring in a file.` |
| Card page headings | `Pictured`, `Other Copies` |
| Card page price | `{price} each`, and above one copy `{value} for {n}`; `No price` |
| Card page pencil | `Edit {finish}, {condition}, {SET} {number}` |
| The same, and the delete detail, in special cases | leave out a missing set or number; when another group differs only in its notes, add `, with notes “{notes}”` or `, without notes` |
| Card page delete | `Delete These Copies`; `Delete This Copy` for one |
| Its question | today's, from `presentation.ts` |
| Its detail, no other copies | today's |
| Its detail, other copies exist | `Only {finish}, {condition} copies of {SET} {number} are deleted. Your other copies stay. This cannot be undone.` |

The words "Nonfoil", "Foil", and "Etched" stay the ones the rest of the app uses.

## Decisions

Owner decisions carry their date; the rest are the plan's.

1. **One entry per printing, with a switch to one per card** (owner, 12/24/2026). The switch and the layout are remembered in Local Storage and stay out of the address, because they are a taste, not a place. Search, filters, and order stay in the address, so Back and bookmarks work. This widens the storage rule by one preference that holds nothing private.
2. **The browser route changes in place.** A second route would leave the old answer with no reader, and Home would need its own. The route keeps its path, so response compression still covers it. The public route, its answer, and its document do not change.
3. **The server makes the entries; the answer stays whole.** The server already holds every group in memory to value and order them, so bundling is cheap there, and one rule serves both views. Pages would add a cursor and a second request to a list that already compresses to half a megabyte on the owner's own machine. The browser limits what it draws instead, which is where the cost was.
4. **Only matching copies count in an entry.** With Foil chosen, an entry shows the foil copies and their value. Showing all copies would make a filtered list add up to more than what was asked for.
5. **The lead group and printing.** The group with the most copies leads, because it is the one the owner most likely means. In Cards, the picture is the printing with the most copies, then the more valuable one. The owner chose this over the most valuable printing on 12/24/2026.
6. **Filters follow the catalog.** The same address keys, the same rule for colors and types, and the same shape of dialog, so one habit serves both pages. The catalog keeps the color and type rule: the new contract reuses those two pieces of `CatalogSearchSql.cs`, and a test holds the two equal for every card the catalog list shows. It does not reuse the list's own exclusion of art cards and memorabilia, which would hide cards the owner has. Colors and types are read only when one is chosen, and only for the cards left by the other filters, because they are the slow part. The owner chose one Filters button over a row of filter buttons on 12/24/2026.
7. **Nothing on the list deletes** (owner, 12/24/2026). Until the count editor arrives, delete lives on the card page behind its confirmation. The pencil goes straight to the form when an entry is one group, which 77% are, and otherwise to the card page, where each group has its own pencil: the form edits one group, and the list must not guess which.
8. **Other Copies on the card page now** (owner's wording, 12/24/2026). With one entry per printing, the list alone can no longer reach each group, so the card page must. It shows them; editing counts in place comes with the next piece.
9. **More entries by scrolling, with a button.** An `IntersectionObserver` presses Show More. The number shown goes into the history entry's state, merged with the router's own, so Back restores it before the browser restores the scroll position. The number shown never shrinks while the page is open, except when the list itself changes.
10. **Building beside `deck-builder-loop`.** It is paused after its group 3 and its plan already merges `main` before group 4. The shared files are test files, the generated contracts, `docs/architecture.md`, and `docs/design/design-system.md`. The README is shared too. New list cases go into `collectionList.test.ts`, which only this change owns. Its later Add To Deck control fills `collectionCardActionsSlotKey` on the card page, so that slot and its props stay as they are.
11. **Colors show their mana symbols** (owner, 12/24/2026), in the filter controls and on the removable tags, with the name beside them. `ManaSymbols.vue` draws them, as on the catalog pages. The six addresses are constants in the collection feature, and a test holds them equal to the checked-in `symbology.v1.json`. The symbol is decoration there: the name is the accessible name, and a symbol that fails to load leaves the name.
12. **No new dependency.** The icons are inline SVG in one small component, `CollectionIcon.vue`, with a fixed set of names. Any new color, size, or radius uses an existing token.

## Interfaces

### Group 2, Catalog Contract

Produces `Features/Catalog/Contracts/CollectionCatalogListPrints.cs`:

```csharp
public sealed record CollectionCatalogListPrint(
    Guid Id, string SetName, string? Rarity, string? ImageUri, string? IconSvgUri);

public interface ICollectionCatalogListPrints
{
    /// One query however many prints; an unknown print is absent; no query for an empty request.
    Task<IReadOnlyDictionary<Guid, CollectionCatalogListPrint>> GetPrintsAsync(
        IReadOnlyCollection<Guid> printIds, CancellationToken cancellationToken);

    /// The requested Oracle cards that fit the catalog list's color and type rules. An empty
    /// filter fits all; no query when both are empty.
    Task<IReadOnlySet<Guid>> FilterOracleCardsAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyList<string> colors,
        IReadOnlyList<string> types,
        CancellationToken cancellationToken);
}
```

Both are read-only, take no lock, and have no readiness gate. A color or type the database cannot store (`IsStorable`, as `CatalogReadService` checks) fits nothing and reaches no query. The implementation sits in `Internal/CollectionSupport`, and uses the color and type fragments of `CatalogSearchSql.cs`, made callable without changing the SQL the catalog list runs.

### Group 3, List And Item Answers

Consumes group 2. Produces:

- `CollectionListParameterBinder` in `Internal/Http`: `by`, `sort`, `q`, and the five filters from the query string, into `CollectionListRequest(By, Sort, Query, Filters)` or a `400` naming the parameter. `sort` and `q` keep their rules and messages. A filter's message is "should have at most 100 value(s)" or "should be at most 64 character(s)".
- `CollectionEntryProductRule` in `Internal/Rules`, pure: groups in the default order and a `By` in, entries out, with the lead group, the lead printing, the counts, the value, and both orders.
- `CollectionListEntry`, with the members "Collection List Entries" names, in that order, snake case, decimals as decimal strings. `finish_counts` has the members `nonfoil`, `foil`, `etched`, and `unknown`, each an `int32`.
- The browser reads return result records of their own. `CollectionListResult`, `CollectionItemResult`, and what the public read fills in keep today's members.
- The browser list's `meta` gains `by`, `total_entries`, and `sets` of `(code, name, icon_svg_uri, copy_count)`.
- The browser item's `print` gains `image_uri`, `rarity`, and `icon_svg_uri`. `CollectionBrowserItemResponse` gains `other_groups` of `(card, image_uri, set_name)`, where `card` is a `CollectionCardSummary`.

The browser's list and item reads get their own interface, `ICollectionBrowserReads`, which replaces `ICollectionSearchReads`, beside `ICollectionReadService`, which the public transport keeps as it is and which gains no member. The item read finds the other groups with `ICollectionCatalogOraclePrints` for the card's prints and one new owner-scoped statement in `CollectionSql.cs` that reads the groups of given prints, or, for a card with no print, those of a game and lower-cased name. It never reads the whole collection, because the edit form uses this route before each save.

The order of work in a list read: group rows; valuation inputs; `q`, `sets`, and `finishes`, from the group; `rarities`, from the list prints; `colors` and `types` for what is left; entries; order. The list prints are read once for all owned prints, since `meta.sets` needs them.

### Group 4, Shared View And Address

- `src/shared/collectionView.ts`: `CollectionView = { by: 'printing' | 'card'; layout: 'grid' | 'list' }`, `readCollectionView()`, and `writeCollectionView(view)`. Storage that throws counts as the default and is not reported.
- `src/shared/ownerQueries.ts`: `collectionListQuery(owner, request)` and its key, where `request` is `{ by, sort, q, filters }`. The key of a request with no search and no filter is the same however it is written.
- `src/shared/collectionUrlContext.ts`: the list's `CollectionRouteValues` gains the five filters.
- Home passes `readCollectionView().by`, the name order, no search, and no filter.

### Group 5, The List Page

Produces `CollectionListView.vue` (state and layout), `CollectionEntryCard.vue` (one entry, both layouts), `CollectionPicture.vue` (the picture or its panel, also for the card page), `CollectionIcon.vue`, `CollectionAddMenu.vue`, and `entries.ts` (names, values, finishes, and the entry a card belongs to). `AnalyticsPanel.vue` goes.

### Group 6, Filters

Produces `CollectionFiltersDialog.vue` and the chips. It copies the catalog dialog's focus and debounce behavior and does not import it: features do not import each other, and the catalog's dialog will be rewritten by a later piece.

### Group 7, The Card Page And The Way Back

- `CollectionDetailView.vue` as "Collection Card Page" says, with `CollectionConfirmDialog.vue` for the delete.
- `listReturn.ts`: a visit remembers the request, the entry opened, its neighbors, the identifiers of every group the card page has shown for it, and the card last looked at. `extendListVisit(owner, card, oracleCardId, groupIds)` runs each time a card page has loaded: when the visit already covers `card`, it adds `groupIds` and makes `card` the last looked at; otherwise it does nothing. So links, pencils, and browser Back between copies all stay inside the visit. `listReturn(owner, cardId)` leads back for any covered identifier. `rememberSavedCard(owner, saved, oracleCardId)` takes the Oracle card of the print that was saved, which the form holds. On return the list looks for the last card's entry, then, only after a delete, the entry opened, its next, and its previous.
- After a delete, the page marks the owner's collection reads stale without refetching them (`refetchType: 'none'`), then opens the list, which refetches. Refetching first would show Card Not Found for a moment. If the owner has already left the page, it refetches as today and does not navigate; the notice still shows.
- An entry is the one for a card when the print matches in Printings, the Oracle card matches in Cards, or, with no print, the game and lower-cased name match, with set code and number in Printings.

## Review Focus

- An entry's count and value are right under every filter, and the entries of an unfiltered list add up to the whole collection's copies and value.
- Colors and types give the catalog's answer, by the test that compares them.
- Nobody else's copies reach `other_groups`, a count, or `meta.sets`.
- `/api/v1/cards`, `/api/v1/cards/{id}`, and `grimoire-public.json` are unchanged.
- Delete is gone from the list, and no other single press deletes.
- Focus and scroll: adding entries moves neither, Back restores the place, and Back To Collection finds an entry far down the list.
- A price beside a picture always says whether it is a total.
- Every MODIFIED requirement equals the main spec's text apart from the intended edits.

## Assumptions

- A set code has one name and one symbol: true for all 127 sets the owner holds. Where a catalog disagreed, the first by name would be used.
- Pictures come from the address the catalog already stores and the catalog pages already show; the content security policy allows it today.
- `special` and `bonus` rarities are offered although the owner holds none, so that the dialog does not change with the collection.

## Risks / Trade-offs

- **The first picture load is heavy.** A screen of 18 pictures is roughly 2 MB from the picture host. They load lazily and are cached by the browser. The smaller size the host offers is not stored; adding it would mean a catalog change. Accepted.
- **A list read does one more catalog query,** measured at 37 to 113 ms. Task 8.4 measures the whole read on a collection of the owner's size, against today's; more than twice today's time is a finding.
- **Drawing thousands of entries** after a long scroll costs memory, as today's list does from the start. Accepted.
- **A group that vanished** while its card page was open answers not found, as before.
- **Deleting takes three presses instead of two:** open the card, Delete These Copies, confirm. The owner asked for delete to be harder to reach.
- **Many tests pin the old rows.** They move to the new page in the same group; an assertion is dropped only when the thing it checks is gone, and the group's evidence lists each.

## Owner Approval

The Repository Owner approved this plan on 12/24/2026 and chose to build it now, with one Filters button (Decision 6), the printing with the most copies in Cards (Decision 5), and the real mana symbols for colors (Decision 11). The approval covers landing the plan on local `main`, the claim, and the build on its own branch. Merging the finished work into `main`, archiving, updating the owner's site, and any push each need a new approval.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1, 12/24/2026 | Independent plan reviewer (subagent) | 4: the way back was lost after a look at, or an edit of, another copy; "agrees with the catalog" was impossible for cards the catalog list leaves out; five files were missing from the write set; `modern-dotnet-platform` still said both lists answer the same | All fixed, with cases added to tasks 2.2, 7.1, and 7.2. All 9 minor points fixed as well, among them: delete moves to the card page in group 3, so no commit lacks it; the item read no longer reads the whole collection; the delete question says what stays |
| 2, 12/24/2026 | The same reviewer | 1: the spec said a delete answered with not found shows the not-found page, while today's behavior and tasks count it as deleted | Fixed in the spec and task 7.2. All 5 minor points fixed: separate result records for the browser reads, the right test files in tasks 3.5 and 3.6, owner checks that still see the browser reads, no flash of Card Not Found, and labels for copies that differ only in notes |
| 3, 12/24/2026 | The same reviewer | None. No further material findings | 1 minor: a delete answered after the owner left the page, now in Group 7 |

## Build Record

| Group | Built | Evidence | Review |
| --- | --- | --- | --- |
