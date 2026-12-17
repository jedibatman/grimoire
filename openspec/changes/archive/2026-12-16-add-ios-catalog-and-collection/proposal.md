## Why

Change 1 (`add-ios-app-foundation`) gives the iPhone app a shell, a bundled read-only catalog, and a `copies` table, but its Collection and Search tabs are placeholders. The owner's first-version scope (decision 3 of 12/8/2026, agent-office page `mobile-app-decisions`) needs both to work: search every card offline, see its prints, prices, and image, and keep the collection with the web's per-copy model, valuation, owned counts, quick add, and exact undo. Decision 5 adds that the phone, when online, refreshes details and prices from Scryfall for the collection's cards at most daily and in small batches, and for any card the owner looks up; images download on view and are cached.

Changes 4 (`add-ios-collection-portability`) and 5 (`add-ios-card-scanning`) both add copies. They need one add path, with the web's validation and a source tag, before they can build.

This is change 3 of the iPhone program that decision record 0009 (written by change 1) names.

**Status: drafted 12/8/2026 from the owner's decisions and the iPhone UX design; plan review closed with no further material findings (design, Review Record); approved by the Repository Owner 12/8/2026 (design, Owner Approval). Claims only after `add-ios-app-foundation` and `collection-lookup-quick-add` are archived (design, Decision 1; tasks, 1.4).**

## What Changes

- **Offline catalog search.** The Search tab searches card and face names over change 1's FTS5 table by word prefix, plus contiguous substring matches ranked after them, one row per Oracle card, filtered by set, rarity, colour identity, and card type with the web's filter rules, and excluding art-series and memorabilia-only cards as the web does. Each row shows the owner's count.
- **Card detail.** Oracle text with mana symbols, every print with its set, number, release date, USD, foil, and etched prices, their age, and the owner's count per print; Add One per print with an exact Undo; and an Add To Collection form.
- **Card images.** Loaded from Scryfall's image servers on view and cached on disk, capped at 300 MB and trimmed least-recently-used to 240 MB. A missing image is a normal state. Settings shows the cache size and Clear Image Cache.
- **Progressive refresh.** Prints are refreshed through Scryfall's `/cards/collection` endpoint, 75 ids a request, at most one request every 600 ms, with a fixed User-Agent and Accept header and a stated back-off. Refresh covers print prices, finishes, and image links only; Oracle text, type lines, and legalities wait for the next build (design, Open Questions 9). Refreshed values go into an overlay table in `user.sqlite` and override the base catalog's for that print; each print the catalog holds is successfully fetched at most once a day, and ids the catalog lacks are never requested. The collection's prints refresh on app activation; any other card's prints refresh when it is viewed. A print Scryfall no longer knows keeps its copies and its base values.
- **The collection.** Add, edit, and delete per group and per copy, the web's exact grouping, representative, resize, finish, and validation rules, the web's finish fallbacks and condition multipliers, and totals. Search by name, set code, or notes; sort by Name, Highest Value, or the phone-only Recently Added; filter by finish, condition, and price.
- **Owned counts, Add One, Quick Add, and exact Undo,** mirroring `collection-lookup-quick-add`.
- **One add path for changes 4 and 5.** `CollectionService.add(_:)` and `addBatch(_:)` in `GrimoireCollection`, with a `CopySource` tag (`search`, `quick_add`, `collection`, `scan`, `import`).
- **Collection Usage Events.** A new `ios-application` requirement with its own event table: `catalog_search`, `card_viewed`, `copy_added`, `copy_edited`, `copy_deleted`, `undo`, `collection_view_changed`, `refresh_done`, and `image_cache_cleared`.
- **Migrations** `0010_catalog_print_overlay`, `0011_catalog_refresh_runs`, and `0012_recent_card_views`.
- **Docs.** The README's iPhone status row and Known Gaps, `docs/architecture.md`'s iPhone section (the app now makes network requests, to Scryfall only), `docs/development/ios.md`, and the design guide's iPhone Mapping (toasts).

- **The shared case table.** `src/contracts/text/case-v1.json`, written by a .NET contract test from the web's `TextCaseMapping`, generated into Swift by `scripts/ios/text-tables.mjs` with a drift check in `pnpm test:scripts`; `TextCase` in `GrimoireData`. Change 4 consumes it (design, Decision 22).

No backend code, frontend, route, API, server schema, Compose, or CI workflow change; the .NET change is one contract test. No new dependency: networking uses `URLSession` and the `Network` framework.

## Capabilities

### New Capabilities

None. `ios-application` is new in change 1; this change extends it.

### Modified Capabilities

- `ios-application`: adds "Offline Catalog Search", "Card Detail On The Phone", "Card Image Cache", "Progressive Catalog Refresh", "Refreshed Print Values", "Phone Collection Grouping And Order", "Phone Collection Valuation And Totals", "Phone Collection Search And Filters", "Phone Collection Changes", "Phone Copy Add Path", "Phone Owned Counts And Add One", "Phone Quick Add", "Phone Exact Add Undo", "Collection And Search Tabs", "Web Text Case Table For The Phone", and "Collection Usage Events". No requirement of change 1 is modified.

## Impact

- **New, owned:** `src/ios/Packages/GrimoireCollection/**`; four new source folders of `GrimoireData` (`Search/`, `Overlay/`, `Refresh/`, `Images/`) and their test folders; migrations `0010` to `0019`; `CollectionEvents.swift` in `GrimoireEvents`; the app target's `Collection/`, `Search/`, and `Components/` folders, two Settings section files, and their tests.
- **New, owned, outside `src/ios`:** `src/contracts/text/**`, `scripts/ios/text-tables.mjs` and its test, and `tests/Grimoire.Server.Tests/Contracts/TextCaseContractTests.cs`.
- **Shared edits:** `AGENTS.md` (the one layout line for `src/contracts/`, the same as change 2's), `src/ios/Grimoire/GrimoireApp.swift` (the UI testing switch's options), `src/ios/Grimoire/AppModel.swift`, `src/ios/Grimoire/Shell/RootTabView.swift`, `src/ios/Grimoire/Settings/SettingsView.swift`, `src/ios/GrimoireTests/AppModelTests.swift`, `src/ios/GrimoireUITests/ShellTests.swift`, `src/ios/GrimoireUITests/LaunchTests.swift`, the migration list file in `GrimoireData`, `ShippedMigrationTests.swift`, `Copy.swift`, and `CatalogStore.swift` in `GrimoireData`, `src/ios/Grimoire/Collection/CollectionEmptyState.swift` (yielded to changes 4 and 5), `README.md`, `docs/architecture.md`, `docs/development/ios.md`, and `docs/design/design-system.md`.
- **Network:** the app's first requests: `https://api.scryfall.com/cards/collection` (print ids only) and the image links the catalog holds on `cards.scryfall.io`. No cookie, account, or personal value is sent.
- **Unchanged:** the web app, `pnpm validate`, CI, `compose.yml`, the `grimoire-app` project, the seed bundle, `catalog.sqlite` and its schema, change 1's tables and events, and the recognition lab.
