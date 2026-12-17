## Context

On 12/8/2026 the Repository Owner decided the iPhone app's first-version scope (agent-office page `mobile-app-decisions`). The decisions this change acts on:

- **Scope (decision 3).** Catalog search and card detail; the collection with the web's per-copy model; owned counts, quick add, and undo; value.
- **Catalog (decision 5).** The app ships a full base catalog with build-day prices and no images. Online, it refreshes details and prices from Scryfall for the collection's cards at most daily and in small batches, and for any card the owner looks up or scans. Images download on view and are cached. Each new build brings a fresh base.
- **Copy fields (decision 8).** The web's; quantity is always 1.
- **Usage insight (decision 9).** Named semantic events, no card names or free text, a contract table per change.

The screens follow the program's iPhone UX design. The rules this change takes from it are stated here in full, so nothing depends on that document: the Collection screen (Value, Copies, and Unique Cards tiles; search by name, set code, or notes; Name, Highest Value, and Recently Added sorts; Finish, Condition, and Price filters as removable chips; one row per exact group with no image), group detail with Edit Group, Add One More, Delete Group, and per-copy Edit Copy and Delete Copy; Quick Add; Search with a set filter, recently viewed cards when idle, and card detail with images loaded on view; toasts above the tab bar with at most one action; the copy rules of decision record 0008 (Title Case labels, sentence-case messages, one filled action per screen, no ellipses on buttons); and every string in Global Constraints, App Strings. The UX design's "Catalog" tab is this app's Search tab.

What exists when this change starts (change 1, archived first, Decision 1):

| Area | Change 1 Provides |
| --- | --- |
| Packages | `GrimoireData` (catalog store, user database, migrations), `GrimoireEvents` (event log), and `GrimoireCollection` as an empty shell depending on `GrimoireData` |
| Catalog | `catalog.sqlite`, read-only and `immutable=1`: `oracle_cards`, `oracle_faces`, `prints` (six prices as decimal text, three finish flags, `image_front`/`image_back` `normal` links), `sets`, `symbols`, and the contentless FTS5 table `oracle_search(name, type_line, oracle_text)` keyed by `oracle_cards.key` |
| User database | `user.sqlite` (`DatabasePool`, WAL) with `copies` (`0001`) and `app_state` (`0002`); migration blocks of ten per change, this change `0010`–`0019` |
| Print links | Binding program amendment (from change 2's review): the phone never clears a `catalog_print_id` because its own catalog lacks that id; it keeps the id as written and shows that the print is not in this catalog. Change 1's reconcile follows that rule; this change's code never clears a link either |
| Events | `UsageEvent`, `EventPayload` (no `String` setter), a contract test reading every active change's event tables, and the rule that only the app target records events |
| Shell | Four tabs (Collection, Search, Scan, Settings), Collection first; placeholders for Collection, Search, Scan; `AppModel` owning `CatalogStore`, `UserDatabase`, `EventLog`; generated design tokens and type styles; the system light or dark appearance (no Appearance control) |
| Network | None. This change makes the app's first requests |

The web rules the phone must match (main specs and the active change `collection-lookup-quick-add`):

| Rule | Source |
| --- | --- |
| Grouping on `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, `notes` | `collection-management` "Per-Copy Persistence And Exact Grouping" |
| Lowest id represents a list group; resize keeps the addressed copy plus the oldest | "Deterministic Representative Copy And Group Resizing" (`CollectionResizingProductRule`) |
| Print-backed MTG identity; finish availability; `unknown` only retained | "Catalog-Backed MTG Identity", "Catalog Finish Availability And Unknown Finish" |
| Normalization, conditions, bounds | "Collection Field Normalization And Validation", "Collection Input Bounds" |
| Finish fallbacks, condition multipliers, `priced` / `missing_finish` / `missing_price` | "Finish-Aware And Condition-Aware Valuation" (`CollectionValuationProductRule`) |
| Totals and the Name and Highest Value orders | "Collection Aggregates And Ordering" (`CollectionOrderingProductRule`) |
| An unlinked MTG group needs a valid print before an update saves | "Catalog Replacement Keeps Collection Copies" |
| Collection search, owned counts, Add One, Quick Add, exact Undo, the `updated_at` invariant | `collection-lookup-quick-add` (`collection-management` and `vue-frontend-application` deltas, design Global Constraints) |
| Name-only search, print-aware filters, special prints, type options, rarity order, price display | `catalog-management` "Readiness-Gated Concept Search And Browse", "Print-Aware Catalog Filtering", "Catalog Card Presentation Semantics" (`FilterOptionProductRule`) |

Scryfall facts (verified in discovery, 12/8/2026): `/cards/collection` takes at most 75 identifiers per request and allows 2 requests a second; other API endpoints allow 10; a real `User-Agent` and an `Accept` header are required; the image servers (`cards.scryfall.io`) have no rate limit; data should be cached at least 24 hours; images must never be cropped to remove the artist or copyright line.

## Goals / Non-Goals

**Goals:**

- Search, card detail, and the collection work fully offline from the bundled catalog and `user.sqlite`.
- The phone's collection rules are the web's, one for one, and tests pin each against the web's examples.
- Refresh is polite to Scryfall, resumable, never blocks the interface, and never changes a copy.
- Changes 4 and 5 get one add path, one effective-price source, one image cache, one refresh entry point, and the toast component, fixed here.

**Non-Goals:**

- Typo-tolerant search and the web's keyword filter (Open Questions 1 and 2), legalities on card detail, rulings, and rules text.
- Refreshing Oracle-level data (Oracle text, type line, legalities, keywords) or learning of prints released after the build: each new build brings them.
- Manual non-MTG entry, decks, value history, EUR or TIX valuation, sync, background refresh while the app is not active.
- Import and export (change 4) and scanning (change 5). This change gives them their add path and leaves the Collection toolbar's Import And Export item and the empty state's Scan Cards action to them.
- Any web change. Recently Added on the web is a separate question (Open Questions 5).

## Decisions

### Decision 1: Claim after change 1 archives, with precise paths

Change 1 owns `src/ios/**` and `scripts/ios/**` while it builds. This change claims only after change 1 is merged and archived, not by asking change 1 to narrow its claim. It also waits for `collection-lookup-quick-add` to be archived (task 1.4), because its spec names that change's requirements.

- This change compiles against change 1's `GrimoireData`, `GrimoireEvents`, `AppModel`, and shell. None of it exists on `main` until change 1 merges, so a narrowed claim would let this change start but not build.
- Change 1 is built on one branch, groups in order (its Decision 16). Narrowing mid-build means a `pnpm change:claim` round on `main` for each slice and leaves its own later groups (shell, Settings) unable to touch files this change would then hold.
- Archive follows merge closely (change 1's task 12.4), so waiting costs almost nothing.

When it claims, this change owns precise subpaths (write set), so later changes can claim disjoint paths beside it. Change 5 depends on changes 1 and 3 (it adds copies through this change's add path), so it waits for this change to merge; change 4 likewise. Files that change 1 created and later changes may also edit (`AppModel.swift`, `RootTabView.swift`, the migration list, `SettingsView.swift`, `ShellTests.swift`) are `shared`. Change 5 adds one `AppModel` member after this change merges; it edits nothing of this change's. `src/ios/Grimoire/Collection/CollectionEmptyState.swift` is excluded from this change's `Collection/**` and listed as shared, because change 5 changes the empty state's action to Scan Cards and change 4 adds import to its sentence.

**Alternative considered.** Change 1 narrows to its remaining groups after group 6 merges a slice to `main`. Rejected: change 1 merges once, at the end, and slicing it to unblock this change adds claim churn for a wait of about a day.

### Decision 2: Where the code goes

| Concern | Home | Why |
| --- | --- | --- |
| Catalog search, symbols, type options, recently viewed | `GrimoireData/Search/` | Reads `catalog.sqlite` through `CatalogStore.database`; no collection knowledge |
| Overlay store and effective prints | `GrimoireData/Overlay/` | Joins the catalog and `user.sqlite`; every package that prices a print reads it |
| Scryfall client, rate limiter, refresher | `GrimoireData/Refresh/` | Writes the overlay; change 5 calls it after a scan |
| Text case table | `GrimoireData/Text/` | `TextCase`, generated from the shared case table (Decision 22); in `GrimoireData` so search can use it and every package above sees it |
| Image cache | `GrimoireData/Images/` | Bytes on disk, no UI types, so the package keeps building for macOS |
| Grouping, valuation, ordering, filters, mutations, owned counts, quick add, undo | `GrimoireCollection` | The brief's home for collection rules |
| Views, toasts, events | App target | Change 1: only the app target records events |

The refresh and image code use `URLSession` and the `Network` framework (`NWPathMonitor`); no dependency is added. No `Package.swift` changes: SwiftPM picks up new folders, and test fixtures are Swift string constants rather than resources. `GrimoireCollection` uses GRDB directly (`writer.write`, `Database`, `ValueObservation`); change 1's Decision 3 already declares the GRDB product as a `GrimoireCollection` dependency (its task 5.2 pins it), so `GrimoireCollection` sources `import GRDB` explicitly and this change adds no dependency edge.

**Alternatives considered.** A sixth package `GrimoireCatalogRefresh`: a cleaner network boundary, but a new package reference in `project.pbxproj` and the test plan (both change 1's), and the brief fixes the package list. Putting the overlay in `GrimoireCollection`: then change 5's scan panel price would depend on the collection package for a catalog fact.

### Decision 3: Catalog search is name-only, by token prefix and substring

The web searches card and face names only (`catalog-management` "Readiness-Gated Concept Search And Browse"); the phone does too, through the `name` column of `oracle_search`, which holds the Oracle name and so every face name of a multi-face card ("Fire // Ice").

- **Query.** The text is trimmed and capped at 200 code points (the field stops accepting more). It is split into tokens on every character that is not a letter or digit (as `unicode61` does). Each token becomes a quoted prefix term (`"bolt"*`, with `"` doubled), joined by `AND`, under the column filter: `name : ("light"* AND "bolt"*)`. A search starts at 2 code points of text, 300 ms after the last keystroke (Quick Add: 250 ms, as the web's).
- **Substring matches.** When the text has at least 3 code points, the search also matches `oracle_cards.name LIKE '%' || ? || '%' ESCAPE '\'` (with `%`, `_`, `\` escaped), always, not only when the prefix search is empty, so `bolt` finds Thunderbolt beside Lightning Bolt, as the web's contiguous-substring match does. `LIKE` ignores case for ASCII letters only; a non-ASCII letter in a different case is found by the prefix search (whose tokenizer folds case and diacritics), not by the substring match. 39,412 rows scan in well under 100 ms.
- **Ranking**, in tiers: 0 the exact name (ASCII case-insensitive); 1 names starting with the text; 2 the other prefix matches, by `bm25(oracle_search, 1.0, 0.0, 0.0)`; 3 names matched only as a substring. Within a tier, `oracle_cards.name` in binary order, then `key`. A card matched both ways takes its prefix tier.
- **Not matched:** typos (the web's bounded typo tolerance; Open Questions 1), type line, and Oracle text.
- **Paging.** 50 Oracle cards a page; the list loads the next page when its last row appears.
- **Set and number mode.** `CatalogSearch.printsBySetAndNumber("m10 146")` reads the first token as the set code and the rest as the collector number, through `CatalogStore.catalogPrints(setCode:collectorNumber:)`. Change 5's Not It? sheet uses it; this change uses it in Quick Add when the text matches `^[A-Za-z0-9]{2,6} [0-9A-Za-z★-]+$`.
- **Representative print** of a result: among the Oracle card's prints that are not special and satisfy the set and rarity filters, released prints (`released_at` on or before today, UTC) first, then `released_at` descending, then `id`. With no such print the concept is not a result (below).

**Alternatives considered.** A trigram tokenizer: substring matching everywhere, but the catalog file is change 1's and its tokenizer is fixed. Searching type line and Oracle text too: the FTS table allows it, but the web does not, and a phone that finds "flying" cards the web cannot would surprise.

### Decision 4: Filters follow the web's rules as far as the catalog schema allows

| Filter | Rule (as the web) | Schema |
| --- | --- | --- |
| Set | A print in that set | `prints.set_code` |
| Rarity | A print at any selected rarity; set and rarity satisfied by the same print | `prints.rarity` |
| Colour identity | Every selected colour is in the identity; `C` alone means an empty identity; `C` with a colour matches nothing | `oracle_cards.color_identity` |
| Card type | Any selected value occurs in the type line, case-insensitive substring | `oracle_cards.type_line` |
| Special products | A concept with only special prints never appears | `sets.set_type`, `sets.name`, `prints.layout`, Oracle type line, text, mana cost |

- **Special print** (the web's rule): set type `art_series` or `memorabilia`, layout `art_series`, set name containing "art series" in any case, or type line, Oracle text, and mana cost all blank with layout `art_series` or `token`.
- **Options.** Sets in `released_at` descending, then code; rarities in the web's order (common, uncommon, rare, mythic, special, then the rest in binary order); types by the web's top-level rule (capitalized ASCII words `^[A-Z][a-z]+$` before the first ` — `, distinct, binary order), computed once from `oracle_cards.type_line` and kept in memory.
- **Browse.** With no text and at least one filter, the result is the filtered concepts in name order. With no text and no filter, the screen shows the idle state (recently viewed cards).
- **Not offered:** the keyword filter (Open Questions 2).

### Decision 5: Card detail presentation

- **Text.** Name, mana cost, type line, Oracle text (faces in order for multi-face cards), and the representative print's artist. Mana symbols render offline as small capsules holding the symbol's text (`{2}{R}` shows "2" and "R"), with the accessibility label from `symbols.english`; no SVG is fetched. Oracle text keeps interior blank lines and drops leading and trailing ones, as the web.
- **Prints.** Every print, special ones included, in `released_at` descending then `id` (change 1's `catalogPrints(oracleID:)` order). Each row: `{SET} #{number}`, the set name, the release date (`Jul 16, 2010`), the prices, and the count.
- **Prices.** USD, foil, and etched as the web's `en-US` display: the USD group when any USD price exists, else the EUR group, else "No Price"; rounded half up to two decimals with comma grouping and a `$` or `€` prefix. Prices come from the effective print (Decision 9).
- **Price age.** One line under the prints: "Prices as of {date}.", where `{date}` is the oldest `pricesAsOf` among the prints shown; when that is more than 7 days before now, a warning line adds "Prices may be out of date." (7 days exactly shows no warning).
- **Opening a card** online queues its prints for refresh (Decision 8) and records it in recently viewed.

### Decision 6: Images are cached on disk, capped, least-recently-used

- **Sizes.** Card detail and group detail show `normal` (488×680 pixels); the enlarged viewer shows `large`; Quick Add and lists show no image. Change 5 picks its own size through the same cache.
- **Where.** `Library/Caches/Grimoire/CardImages/`, one file per image named by the SHA-256 hex of the full URL (so a refreshed link with a new version query is a new file) with the URL's extension. The system may purge `Caches`; a purged image loads again on view.
- **Cap and eviction.** When the total exceeds 300 MB after a write, files are deleted oldest-access first until at most 240 MB remain. Access is the file's modification date, touched on a read when it is more than an hour old. The total is computed once per launch by listing the folder and kept in memory.
- **Fetching.** At most 4 downloads at once, 30-second timeout, no retry (the next view tries again). A 404 or a body that is not an image is remembered for 10 minutes in memory, so a list does not refetch it. Decoded images are held in an in-memory cache of at most 50 MB.
- **Display.** Aspect-fit at the card's 488:680 ratio, never cropped, so the artist and copyright line always show. A missing image is a normal state: a placeholder with the card name, and "Image not downloaded." when offline. Never an error.
- **Clear Image Cache** in Settings deletes the folder's files and records `image_cache_cleared`.

**Alternatives considered.** `URLCache` with a disk capacity: simpler, but it obeys the server's cache headers, gives no size readout, and cannot be cleared per kind. An index table in `user.sqlite`: exact LRU, but a database write for every image view, and a cache that the system purges would leave stale rows.

### Decision 7: Refresh through `/cards/collection` only

- **Endpoint.** `POST https://api.scryfall.com/cards/collection`, body `{"identifiers":[{"id":"<print id>"},…]}` with 1 to 75 identifiers. One endpoint for every refresh, so one limiter. A single card's prints (usually fewer than 75) are one request.
- **Headers.** `User-Agent: Grimoire-iOS/<MARKETING_VERSION>`, `Accept: application/json`, `Content-Type: application/json`. Nothing personal: no contact, account, or device value.
- **Session.** An ephemeral `URLSession` with no cookie storage and no `URLCache`; 30-second request timeout.
- **Rate.** One request in flight; each request starts at least 600 ms after the previous one started (at most 1.67 a second, under Scryfall's 2).
- **Response.** `data[]` card objects matched by `id`; `not_found[]` identifiers. Read from each card: `prices.usd`, `usd_foil`, `usd_etched`, `eur`, `eur_foil`, `tix` (decimal strings or null); `finishes` (`nonfoil`, `foil`, `etched` membership); `image_status`; `image_uris.normal` or `card_faces[0].image_uris.normal`, and `card_faces[1].image_uris.normal` when faces carry images (change 1's catalog rule). A card whose `id` was not requested is ignored. A price string that is not a non-negative decimal is stored as null.
- **Back-off.**
  - `429`: wait `Retry-After` seconds (clamped to 1–600) or 60, retry the batch once; a second `429` ends the run as `rate_limited`.
  - `5xx`, timeout, or connection error: retry the batch after 2, 4, and 8 seconds; a fourth failure ends the run as `failed`.
  - Any other status, or a body that is not the expected list: the run ends as `failed`, no retry.
  - The network becomes unavailable: the run ends as `offline`.
  - The app leaves the foreground: the run is cancelled as `interrupted`.
  - After `rate_limited` or `failed`, no run of any trigger (`schedule`, `view`, or `manual`) starts for 1 hour: a `view` request during that hour sends nothing, and `refreshNow()` returns nil. Settings shows "Scryfall asked Grimoire to slow down. Will try again after {time}." or "Couldn't refresh. Will try again after {time}." and disables Refresh Now until then. After `offline` or `interrupted`, the next activation or network return resumes at once.
- **Progress** is written per batch (Decision 9), so a stopped run loses at most one batch.

**Alternatives considered.** `GET /cards/:id` per card (10 a second): one request per print, so a 1,200-print collection costs 1,200 requests instead of 17. Scryfall's bulk data files: hundreds of megabytes a day for a phone, against the owner's "small batches".

### Decision 8: When prints refresh

- **Per-print rule.** A print is due when the bundled catalog holds it (`CatalogStore.existingPrintIDs(among:)`) and it has no overlay row or its row's `fetched_at` is more than 24 hours old (7 days for a `missing` row). A print id the catalog lacks is never requested: it has no base print to overlay, and its overlay row would be purged each run, which would make it due forever. No print is successfully fetched twice in 24 hours, whatever triggered it.
- **Back-off covers every trigger** (Decision 7).
- **Collection (`schedule`).** Each time the app becomes active (change 1's `sceneBecameActive()`, which also covers a cold launch, so a cold start triggers once), when the network is available and not in Low Data Mode, no run is in progress, and no back-off hour is pending, the refresher starts a run over the collection's due prints (distinct non-null `catalog_print_id` that the catalog holds), oldest `fetched_at` first (never-fetched first of all). Cellular is allowed; a 1,200-print collection is about 17 requests.
- **On view (`view`).** Opening card detail or (change 5) a scan answer queues that card's due prints at the front, and opening group detail queues the group's one print when it is due. If a run is in progress they join it; otherwise a `view` run starts, also in Low Data Mode, since the owner asked for that card. While the network is unavailable or a back-off hour is pending, a `view` request starts no run and records nothing, so viewing cards offline records no `refresh_done`.
- **Manual (`manual`).** Settings' Refresh Now starts a run over the collection's due prints. It is disabled while a run is in progress, during the back-off hour, or when no collection print is due, with "Next refresh after {time}" (the earliest due time). The section has the refresher look at the collection (`lookAtCollection()`) when it opens and 100 ms after the last commit to the collection while it is shown, so a print added since the last run turns Refresh Now on (clarified 12/16/2026 by the orchestrator).
- **Foreground only.** No background task; refresh runs while the app is active.

### Decision 9: Refreshed values live in an overlay table and override per print

The catalog is immutable, so refreshed values go into `catalog_print_overlay` in `user.sqlite` (migration `0010`, Global Constraints). One row per print: `status` (`present` or `missing`), `fetched_at`, the three finish flags, the six prices, and the image fields.

- **Override.** An overlay row applies when its status is `present` and its `fetched_at` is later than the bundled catalog's `seed.source_updated_at`. Then the print's six prices, its finishes, and its image fields are the overlay's, nulls included (a price Scryfall no longer has is no price). Otherwise every value is the catalog's. Identity (name, set, number, Oracle card) always comes from the catalog.
- **Price date.** `pricesAsOf` is the applied overlay's `fetched_at`, else the catalog's `seed.source_updated_at`.
- **A new build.** Its catalog's newer source date retires older overlay rows by the rule above, without a write. The refresher deletes overlay rows whose print the catalog lacks or whose `fetched_at` is older than the catalog's source date, at the start of each run.
- **Who reads it.** `EffectiveCatalog` merges catalog and overlay into `EffectivePrint`. Valuation, finish validation, card detail, and change 5 use it; nothing reads the overlay table directly.
- **Not in the backup.** The overlay is a cache; change 4's backup format carries copies only.

**Alternatives considered.** A separate `refresh.sqlite` in `Caches`: the system could purge it and silently revert prices to the build's. Overwriting `catalog.sqlite`: it is in the signed bundle and opened `immutable=1`. Keeping only prices: then a print that gains a foil finish after the build could not be added as foil.

### Decision 10: A print Scryfall no longer lists keeps its copies

When `not_found` names a print, its overlay row becomes `status = 'missing'` with `fetched_at` and no values. The print keeps its base catalog values; its card detail row says "Scryfall no longer lists this printing."; it is due again after 7 days instead of 24 hours. Copies are not changed.

The phone never clears a print link (the program's binding print-link rule). When a new build's catalog lacks a copy's print, the copy keeps its `catalog_print_id`; it has no effective print, is valued `missing_price`, shows "Print Not In This Catalog", and offers Choose Printing. A later build that has the print again prices it with no change to the copy.

**Alternative considered.** Unlink the copies at once. Rejected: one transient Scryfall answer would strip links that cannot be restored automatically, the web never unlinks on a refresh, and the binding print-link rule forbids it.

### Decision 11: The collection is grouped and valued in memory

`CollectionService.snapshot(_:)` reads every copy (one query), the effective prints of their distinct print ids (catalog reads in chunks of 500 ids, overlay likewise), and builds groups, valuation, totals, search, filter, and sort in Swift. At the web's import cap of 25,000 copies this is a few megabytes and well under a second on the simulator (Global Constraints, Performance). The snapshot is rebuilt after every commit to `copies` or `catalog_print_overlay`: `CollectionService.changes()` yields through a GRDB `DatabaseRegionObservation` of both tables, and its caller debounces it 100 ms. `catalog_print_overlay` is a `WITHOUT ROWID` table, whose changes SQLite's update hook does not report, so every writer to it must call `notifyChanges(in:)` for the table in the same transaction.

- **Group key:** the eight fields, compared exactly (a nil and a value differ).
- **Representative:** the lowest copy id in lower-case text order.
- **Name order:** the web's grouped list order, `ORDER BY lower(c.name), c.set_code, c.collector_number, c.finish, c.condition, c.notes NULLS LAST` in `CollectionSql` (PostgreSQL's ascending default puts nulls last, and the C collation compares bytes): the name lower-cased by `TextCase.lower`, then set code, collector number, finish token, condition token, and notes, each compared by UTF-8 bytes as stored with nil last, then the representative id (clarified 12/16/2026 by the orchestrator).
- **Lower-casing** (the Name order's and the identity key's names, and the identity key's notes) is `TextCase.lower(_:)` in `GrimoireData`, read from the shared case table generated from the web's `TextCaseMapping.Downcase` (Decision 22): each scalar replaced by its `lower.full` mapping, with no context or locale rule (no final-sigma form), so U+0130 becomes `i̇`. Swift's `String.lowercased()` and `Unicode.Scalar.Properties` are not used in this code, so the phone follows the web's Unicode data, not the device's. The web's collection search lower-cases with `ToLowerInvariant`, which the table's `lower.simple` records and which differs from `Downcase` only for U+0130: `Rune.ToLowerInvariant` leaves U+0130 unchanged in both globalization modes, so its `simple` is 304, while `Downcase` gives `i̇`. Likewise `Rune.ToUpperInvariant` leaves U+0131 unchanged (its `upper.simple` is 305) while `Upcase` gives `I`. Collection search lower-cases the needle and each field with `TextCase.lowerSimple(_:)`, the table's `lower.simple`, as the web's `ToLowerInvariant` does, so `İzmir` is found by `İz` and not by `iz` or `i̇z` (clarified 12/16/2026 by the orchestrator); the orders use `full`. Tests pin U+0130, `Σ`, `ẞ`, and an ASCII name.
- **Highest Value:** estimate descending, unavailable last, ties by the web's identity key (`CollectionOrderingProductRule.CompareIdentity`): the name lower-cased, then set code and collector number (nil as empty), finish token, condition token, then notes present before absent, lower-cased; strings compared by UTF-8 bytes; then the Name order, since the web sorts its Name-ordered list stably (clarified 12/16/2026 by the orchestrator).
- **Recently Added** (phone only): the group's newest `inserted_at` descending, ties by the name order.

**Alternative considered.** Grouping in SQL: the catalog and user databases are separate files, and attaching the immutable catalog to the user pool adds a second read-only mode to keep right, for no gain at this size.

### Decision 12: Valuation and totals are the web's, in `Decimal`

- **Base price:** `nonfoil` the USD price; `foil` the foil price, else USD; `etched` the etched price, else foil, else USD; `unknown` none.
- **Status:** `missing_price` without a print or copies; `missing_finish` for `unknown` with a print; `missing_price` without a base price or a multiplier; otherwise `priced`.
- **Estimate:** `unit × (copies × multiplier)` in `Decimal`, full scale; rounded half up to two decimals only for display.
- **Totals:** copies, groups, priced groups, groups missing a finish, groups missing a price, and the sum of priced estimates. Totals always describe the whole collection, whatever the search or filters.
- **Value caption:** "{n} groups have no price. Prices as of {date}." where `{n}` counts `missing_price` and `missing_finish` groups and `{date}` is the oldest `pricesAsOf` among priced groups; "1 group has no price." singular; the first sentence is dropped when `{n}` is 0; "No group has a price yet." when none is priced.

### Decision 13: Changes are the web's mutations, plus per-copy edit and delete

Every change runs in one `UserDatabase.writer.write` transaction; GRDB serializes writers, which gives the web's "serialized group mutation" on one device. Inside, the service re-reads the addressed copy and its group, validates the result against the effective catalog, writes, and commits; any failure leaves every copy unchanged.

- **Update a group** (Edit Group): a partial change of print, finish, condition, notes, and copies (1 to 5,000) applied to every copy of the addressed group; the web's resize (keep the addressed copy and the oldest others by `inserted_at` then id; delete the rest; insert copies for an increase). A new print sets name, set code, and collector number from the catalog and keeps the finish when the new print offers it, else takes its default. `unknown` may be kept, never introduced. No write clears a `catalog_print_id`. By the group's print state:
  - **No print** (an MTG group with a null `catalog_print_id`): any update must give a valid print, the web's rule for an unlinked group.
  - **Not in this catalog** (a print id the bundled catalog lacks, kept by change 1's "Print Links Kept As Written"): condition, notes, and copies may change, keeping the print id and finish as written; a finish change alone is refused with `printRequired`, because no finish list can be checked, and is allowed together with a new valid print (Choose Printing, which is optional).
  - **Catalog unavailable** (change 1's catalog failed to open), for every group: condition, notes, and copies may change, keeping the print id (or its absence) and finish as written, including MTG groups with no print, since no print can be chosen; a print change is refused with `catalogUnavailable`, and a finish change with `printRequired`.
- **Update one copy** (Edit Copy, phone only): the same fields except copies, applied to that copy alone, so it leaves its group.
- **Delete a group** removes every copy of the addressed group; **delete a copy** removes one.
- **`updated_at` invariant:** every write that changes a copy sets `updated_at` to the later of now and `inserted_at` plus one second, as the web's `GREATEST(@now, inserted_at + interval '1 second')`. Exact Undo depends on it (Decision 16). A test fails when any `UPDATE copies` in `GrimoireCollection` does not go through the one helper that applies it.
- **Timestamps** are whole seconds (`Timestamp.wholeSeconds`). New ids are lower-case UUIDs.
- **Non-MTG copies** (from a web backup, change 4) group, value (`missing_price`), and edit (finish, condition, notes, copies) like the web's; this change offers no manual entry.

### Decision 14: One add path, with a source tag, for every surface

`CollectionService.add(_:)` adds 1 to 5,000 copies of one identity and answers the inserted ids (sorted by text), the resulting group, the owner's copies of that print, and whether the finish fell back. `addBatch(_:)` adds several identities in one transaction, all or nothing, for change 4's ManaBox import (at most 25,000 copies, the web's cap). Each request carries a `CopySource` (`search`, `quick_add`, `collection`, `scan`, `import`), which the caller passes to the `copy_added` event; the service stores nothing of it.

- **Identity** is `.print(id)` (MTG, validated against the effective catalog) or `.sameAs(copyID)` (Add One More). `.sameAs` copies all eight grouping fields of that copy (game, name, set code, collector number, print id, finish, condition, notes) and ignores the request's finish, condition, and notes. It is refused when the copy's finish is `unknown` (`unknownFinishNotAllowed`) and when an MTG copy's print is absent or not in this catalog (`printRequired`), because a new copy must meet the create rules. Group detail hides Add One More on those groups.
- **Catalog unavailable:** every add is refused with `catalogUnavailable`.
- **Finish** is `.printDefault`, `.exactly(f)` (refused when the print does not offer it: the web's rule and Quick Add's Foil refusal), or `.preferred(f)` (falls back to the print default and reports it: change 5's "No foil finish. Saved as Nonfoil.").
- **Print default finish:** the first of the effective print's finishes in nonfoil, foil, etched order; `nonfoil` when it declares none (the web's `defaultFinish`).
- Change 4's backup restore keeps copy ids and timestamps from the file and is exempt from the create rules (change 2), so it writes through its own path, not this one.

### Decision 15: Owned counts come from one in-memory index

`OwnedCountIndex` holds the owner's copies per print id (`SELECT catalog_print_id, count(*) … GROUP BY 1`) and maps prints to Oracle cards through the catalog. It is rebuilt after each commit to `copies` (the same observation as Decision 11). `ownedCounts(oracleIDs:)` and `printCount(printID:)` read it in memory; print-less copies are never counted. Rows show "Owned: {n}" or "Not Owned", and nothing until the index has loaded, so the phone never says "Not Owned" for a count it does not know (the web's rule).

### Decision 16: Quick Add, Add One, and Undo mirror the web

- **Undo** deletes each listed copy whose `updated_at` equals its `inserted_at` and answers `removed`, `changed` (kept), and `missing` counts, in one transaction. A copy whose print is not in this catalog is still removed when untouched (the web's catalog-replacement case). Only adds made by Add One, Add One More, and Quick Add offer Undo; the Add To Collection form does not (the web's non-goal).
- **Add One** (card detail print row): one copy, print default finish, Near Mint, no notes; a toast "Added 1 {name} ({SET} #{number}). You now own {n}." with Undo, replacing any earlier Add One toast (one toast key, so only the last Add One can be undone from a toast).
- **Quick Add** (a sheet from the Collection toolbar): settings Finish (Print Default, Foil), Condition (Near Mint default), and Set (Any Set), kept across visits in `UserDefaults`; the Card Name field searches from 2 code points, 250 ms after the last keystroke, up to 8 cards limited to the set, each showing `{name} · {SET} #{number}`, "({n} prints)" when more than one, and the owned count. Return or Add One adds the first (or tapped) option with the settings; the field keeps focus with its text selected. Return while results for the current text are pending waits for them and adds their first option; it never adds an option from earlier text. Other Prints lists the card's prints in the set. Full Form opens Add To Collection for that print. A Foil setting on a print without foil adds nothing and shows "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." Each add goes at the top of Added This Visit, in memory, lost when the sheet closes, with Undo per row; no toast.
- **Strings** are the web's, listed in Global Constraints.

**Alternative considered.** Keeping Quick Add's settings only for the visit. The web keeps them in the URL so a reload keeps them; a phone has no reload, and a card show session spans many visits. Open Questions 7.

### Decision 17: Toasts are one shared component

`ToastCenter` (an `@Observable` in the app target's `Components/`) shows one toast above the tab bar, with a message and at most one action, keyed so a new toast with the same key replaces the old one. A toast with an action stays until it is dismissed (swipe), replaced, or its screen disappears; others leave after 5 seconds. Under Reduce Motion it fades instead of sliding. VoiceOver announces the message. Change 5 uses the same component.

### Decision 18: Events

The app target records the events of the "Collection Usage Events" requirement (Global Constraints, Event Table) through `CollectionEvents.swift` in `GrimoireEvents`. Search and collection-view events are recorded when results settle (after the debounce), never per keystroke. No payload holds a name, query, set code, note, or id. `copy_added`'s `source` already lists `scan` and `import`, and `copy_edited` and `copy_deleted`'s `source` lists `scan`, so changes 4 and 5 record them without modifying this requirement.

### Decision 19: Views and the UI test mode

- **Collection tab:** `CollectionView` (stat tiles, search, sort menu, filter sheet and chips, group rows, Quick Add), `GroupDetailView`, `EditGroupSheet` (also Edit Copy, without the stepper), `ChoosePrintingSheet`, `QuickAddSheet`, `FilterSheet`. Rows show no images.
- **Search tab:** `CatalogSearchView` (field, filter sheet, rows, idle recently viewed), `CardDetailView`, `AddToCollectionSheet` (locked to one print, as the web's add-print dialog: the representative print from the filled action, or a print row's own from its context menu, or Quick Add's Full Form option; finish limited to that print, condition, notes, count 1–5,000), `CardImageView`, `ImageViewer`.
- **Settings:** `CatalogRefreshSection` (status line and Refresh Now) and `ImageCacheSection` (size and Clear Image Cache) join change 1's Settings list, Catalog section first.
- **App model.** Change 1's `AppModel` Interfaces block names this change's members. They are optional where a store can be missing, so each failure stays local (change 1: "each store fails on its own"):
  - `effectiveCatalog: EffectiveCatalog?`: present whenever the catalog or the user database is ready, nil only when both failed. `EffectiveCatalog` takes an optional `UserDatabase`: without one there is no overlay and every print shows its bundled values, so card detail still shows prices; it then shows no owned count, no Add One, no Add To Collection, and no refresh, and records no recent view.
  - `collection: CollectionService?`: nil only when the user database is unavailable; the Collection tab then shows change 1's collection-unavailable state.
  - `EffectiveCatalog` also takes an optional `CatalogStore`: when the catalog is unavailable, every print resolves to nil, groups are `missing_price` with print state `catalogUnavailable`, the Collection screen shows change 1's catalog problem string above the list, adds are refused, and edits follow Decision 13's catalog-unavailable rule. Browsing, searching, editing condition, notes, and copies, deleting, and Undo still work.
  - `catalogSearch: CatalogSearch?`: nil when the catalog is unavailable; the Search tab shows change 1's catalog problem string.
  - `refresher: CatalogRefresher?`: nil unless both the catalog and the user database are ready.
  - `images: CardImageCache?`: nil when the cache folder cannot be created; images then show their placeholder.
  - `toasts: ToastCenter`, always present.
  - `networkStatus: any NetworkStatus`, always present: the same instance the refresher gets (the `networkStatus` init option; `FixedNetworkStatus(available: false)` under the UI test switch), so change 5's Scan screen reads it. It is this change's own member, beyond the six change 1 names.
  - `sceneBecameActive()` and `sceneEnteredBackground()` also call `refresher?.appBecameActive()` and `appEnteredBackground()`; each completed run records `refresh_done`. `sceneEnteredBackground()` awaits the run `appEnteredBackground()` stopped (`stoppedRun()`) and records its `refresh_done` before it writes the usage log, so an interrupted run is in the log even when iOS suspends the app right after; the run listener then skips that run, so it is recorded once (clarified 12/16/2026 by the orchestrator).
- **UI tests** extend change 1's `GRIMOIRE_UI_TESTING=1` switch, which `GrimoireApp.swift` reads inside `#if DEBUG` and which already gives an in-memory user database and event log, the real catalog, Collection as the first tab, and (from `GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY`) the `exportDirectory` init option; this change keeps passing it. Under the same switch, `GrimoireApp` passes this change's `AppModel` init options (Interfaces Produced): `refreshTransport` an `OfflineScryfallTransport` that throws `URLError(.notConnectedToInternet)` for every request, `networkStatus` a `FixedNetworkStatus(available: false)`, and `imageDirectory` a new folder under the temporary directory. Release builds pass nothing and get the defaults: `URLSessionScryfallTransport()`, `SystemNetworkStatus()`, and nil, meaning `Library/Caches/Grimoire/CardImages/`. One transport serves both the refresher and the image cache. The three types live in `GrimoireData/Refresh/`, public, so package tests use them too; only the app's `#if DEBUG` branch passes the offline pair. Tests name real cards (Lightning Bolt, Counterspell).
- **Cold launch records nothing new.** A `schedule` run starts only when a print is due and the network is available, and records `refresh_done` only when a run started; under the switch the network is unavailable and the collection empty, so no run starts. `collection_view_changed` is recorded only on a change, not on the first load, and no event is recorded on a tab selection. So change 1's "Events 3" in `ShellTests.swift` stays 3; this change's edit to that file adds a `scrolledTo` helper for the Settings rows its sections push down, and asserts the count is still 3.
- **Accessibility:** Dynamic Type to AX5 (rows stack trailing values), 44-point targets, swipe actions named with the card name, one filled action per screen, the design guide's copy rules.

### Decision 20: Migrations `0010` to `0012`

`0010_catalog_print_overlay`, `0011_catalog_refresh_runs`, `0012_recent_card_views` (DDL in Global Constraints), each in its own file under `GrimoireData/Sources/GrimoireData/Migrations/` and one line each in the migration list. They create only this change's tables. `0013`–`0019` stay free for this change's later fixes.

### Decision 21: One build branch, groups in order

One contributor builds on `change/add-ios-catalog-and-collection/a`, groups 2 to 13 in order, each reviewed at its tier before the next. Groups 3, 4, and 5 touch disjoint folders and may be built in any order after group 2.

### Decision 22: The shared case table is this change's

The phone's collection, catalog, and import code (name order, search, set codes, ManaBox keys) must lower-case (and, for change 4, upper-case) exactly as the web's `TextCaseMapping` does, whatever Unicode version the device ships. Code that mirrors the recognition lab's own casing (change 5's recognizer, which follows the lab's Python with Swift's own casing) is outside this rule. This change builds before change 4, so it owns the one shared table, its writer, its Swift generator, and `TextCase`; change 4 consumes them and drops its own `uppercase-v1.json` (the coordinator's decision of 12/8/2026).

- **The table.** `src/contracts/text/case-v1.json` (format in Global Constraints): every scalar whose full or simple lower or upper mapping differs from itself.
- **The web's casing varies with the host.** `Rune.ToLowerInvariant` and `ToUpperInvariant` read the host's ICU when one is loaded: macOS for `pnpm validate` and Ubuntu 24.04's ICU 74 in CI. Production's `runtime` stage installs no `icu-libs`, so production runs in .NET's invariant globalization mode, whose case data ships inside the .NET runtime, not the OS. The hosts differ: a newer ICU maps letters an older one does not (on the owner's Mac, U+A7CB to U+0264 and U+1C89 to U+1C8A, which ICU 74 leaves alone), and every ICU host upper-cases U+017F `ſ` to `S`, which invariant mode leaves alone and `TextCaseMapping`'s SpecialCasing table does not cover.
- **Written in invariant mode, on the host (the coordinator's ruling of 12/8/2026).** The writer runs on the developer's machine with the SDK pinned in `global.json` and `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true`, which reproduces production because production has no ICU and its case data comes from the same .NET runtime version. No Docker is involved. The commands, recorded in task 6.4 and `docs/development/ios.md`, build first without the variable, because a rebuild of `Grimoire.Server` in invariant mode fails the build on OpenAPI drift, then run the writer with `--no-build`:

  ```bash
  dotnet build tests/Grimoire.Server.Tests -c Release
  GRIMOIRE_TEXT_CASE_WRITE=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true dotnet test --project tests/Grimoire.Server.Tests -c Release --no-build --filter-class Grimoire.Server.Tests.Contracts.TextCaseContractTests
  ```

  Revisit this if the `runtime` image ever installs `icu-libs`: production would then follow Alpine's ICU, and the writer would have to run there.
- **Writer.** With `GRIMOIRE_TEXT_CASE_WRITE=1`, `tests/Grimoire.Server.Tests/Contracts/TextCaseContractTests.cs` enumerates every Unicode scalar value, applies `TextCaseMapping.Downcase`, `Rune.ToLowerInvariant`, `TextCaseMapping.Upcase`, and `Rune.ToUpperInvariant`, and writes the file in the deterministic format of Global Constraints, so a rewrite diffs line by line.
- **Check, tolerant of host skew.** Without the variable the test parses the file as JSON (it does not compare bytes) and computes the host's mappings, then: (1) every scalar that both the file and the host map, in either table, has exactly the file's `full` and `simple` values; (2) a scalar that only one side maps is tolerated and counted in the test output when it is at or above U+0250; below U+0250 the one allowed one-sided entry is U+017F's upper case (ICU gives `S`, invariant mode none), and any other fails; (3) `TextCaseMapping`'s own overrides match exactly on every host: U+0130's lower case, every entry of its SpecialCasing upper-case table, and U+0131's upper case. The test runs in `pnpm validate` and CI with the other .NET tests.
- **Generated into Swift.** `scripts/ios/text-tables.mjs` writes `src/ios/Packages/GrimoireData/Sources/GrimoireData/Text/TextCaseTables.generated.swift` from the table; `--check` exits 1 on drift. `scripts/ios/text-tables.test.mjs` runs the check in `pnpm test:scripts`, so CI holds the chain from the web's code to the Swift file with no Xcode.
- **`TextCase`** (`GrimoireData/Text/TextCase.swift`) maps scalar by scalar from the generated tables; a scalar not in a table maps to itself.

**Alternatives considered.** Swift's `Unicode.Scalar.Properties` mappings: tied to the device's Unicode data, which can differ from the server's. An exact table check on every host: fails on whichever host's ICU differs from the writer's. Leaving the table to change 4: change 4 builds after this change, so this change would ship a second implementation that change 4 then replaces.

### Plan Approval

Approved: [Owner Approval](#owner-approval) records it (task 1.3).

## Global Constraints

### Valuation (from `collection-management` "Finish-Aware And Condition-Aware Valuation")

| Finish | Base USD Price, In Order |
| --- | --- |
| `nonfoil` | USD |
| `foil` | USD foil, then USD |
| `etched` | USD etched, then USD foil, then USD |
| `unknown` | none (`missing_finish` when the group has a print) |

| Condition | Token | Label | Multiplier |
| --- | --- | --- | --- |
| Mint | `mint` | Mint | 1.10 |
| Near Mint | `near_mint` | Near Mint | 1.00 |
| Light Played | `light_played` | Light Played | 0.85 |
| Moderately Played | `moderately_played` | Moderately Played | 0.70 |
| Heavily Played | `heavily_played` | Heavily Played | 0.50 |
| Damaged | `damaged` | Damaged | 0.30 |

Estimate = unit × (copies × multiplier), `Decimal`, unrounded; display rounds half up to cents.

### Limits

| Limit | Value |
| --- | --- |
| Copies per add or group update | 1 to 5,000 |
| Copies per `addBatch` | at most 25,000 |
| Notes | at most 255 characters; blank becomes none |
| Name, set code, collector number | at most 255 characters |
| Collection search text | trimmed, then at most 200 code points (the field stops accepting more) |
| Catalog search text | at most 200 code points; searches from 2 |
| Catalog search page | 50 Oracle cards |
| Substring matches | from 3 code points, always, ranked after prefix matches |
| Quick Add options | at most 8; 250 ms debounce; from 2 code points |
| Search and collection debounce | 300 ms |
| Recently viewed cards | 20 newest |
| `updated_at` on any change | the later of now and `inserted_at` + 1 second |

### Scryfall

| Setting | Value |
| --- | --- |
| Endpoint | `POST https://api.scryfall.com/cards/collection` |
| Identifiers per request | 1 to 75 |
| Requests in flight | 1 |
| Spacing between request starts | at least 600 ms |
| Request timeout | 30 s |
| `User-Agent` | `Grimoire-iOS/<MARKETING_VERSION>` |
| `Accept` | `application/json` |
| `Accept-Language` | `en`, on every API and image request, set in the transport's session configuration in place of the device's languages (clarified 12/16/2026 by the orchestrator) |
| Redirects | Followed only to `https` on `api.scryfall.com` or `cards.scryfall.io`; any other redirect answers as its 3xx response (clarified 12/16/2026 by the orchestrator) |
| Image links kept | only a link that is `https` on the host `cards.scryfall.io`; any other is stored as nil, and the card's other values are kept (clarified 12/16/2026 by the orchestrator) |
| `429` | wait `Retry-After` (1–600 s) or 60 s; retry once; then stop as `rate_limited` |
| `5xx`, timeout, connection error | retry after 2, 4, 8 s; then stop as `failed` |
| Other status or bad body | stop as `failed` |
| Back-off after `rate_limited` or `failed` | no run of any trigger (`schedule`, `view`, `manual`) for 1 hour; Refresh Now disabled |
| A print is due | the bundled catalog holds it, and it has no overlay row or `fetched_at` older than 24 h (`missing` rows: 7 days) |
| Run history kept | 100 newest rows |

### Image Cache

| Setting | Value |
| --- | --- |
| Folder | `Library/Caches/Grimoire/CardImages/` |
| Image host | only `https` on `cards.scryfall.io`; any other URL, bundled or refreshed, gets the not-available answer with no request (clarified 12/16/2026 by the orchestrator) |
| File name | SHA-256 hex of the URL, plus its extension |
| Cap | 300 MB (314,572,800 bytes) |
| Trim to | 240 MB (251,658,240 bytes), oldest access first |
| Access touch | on read, when the modification date is over 1 hour old |
| Concurrent downloads | 4 |
| Download timeout | 30 s |
| Failed image memory | 10 minutes, in memory |
| Decoded image memory | 50 MB |
| Detail size | `normal`; enlarged `large` |

### Performance (Recorded In The Build Record; Simulator Bounds Are Test Gates)

| Measure | Simulator Gate | Device Target |
| --- | --- | --- |
| `snapshot` of 25,000 synthetic copies over 5,000 prints | under 3 s | under 1 s |
| Catalog search, two-token prefix, first page | under 500 ms | under 150 ms |
| Catalog browse by a filter alone (Rarity = common, no text), first page and offset 500 | under 500 ms (measured 12/16/2026 on the simulator: 79 ms and 68 ms alone, 228 ms and 79 ms in a full `pnpm ios:test`, from 472 ms and 312 ms alone before the page's cards were chosen first) | not set |
| Owned count index rebuild, 25,000 copies | under 2 s | under 500 ms |

### `src/contracts/text/case-v1.json`

```json
{
  "lower": [
    { "cp": 65, "full": [97], "simple": 97 },
    { "cp": 304, "full": [105, 775], "simple": 304 }
  ],
  "source": "TextCaseMapping.Downcase, Rune.ToLowerInvariant, TextCaseMapping.Upcase, Rune.ToUpperInvariant",
  "table": "grimoire-text-case",
  "upper": [
    { "cp": 97, "full": [65], "simple": 65 },
    { "cp": 223, "full": [83, 83], "simple": 223 }
  ],
  "version": 1
}
```

- One entry per scalar value whose full or simple mapping differs from itself, ordered by `cp`; `full` is the code point list of `Downcase` or `Upcase`, `simple` the code point of `Rune.ToLowerInvariant` or `Rune.ToUpperInvariant`, which is the scalar itself when only the full mapping differs (U+0130 lower, U+0131 upper). The example values illustrate the shape; the test writes the real ones.
- Sorted keys, two-space indentation, one entry per line, a final newline. No Unicode version field: .NET exposes none, and the writer is fixed by Decision 22.
- The .NET test compares parsed JSON under Decision 22's tolerance rule; `scripts/ios/text-tables.mjs --check` compares the generated Swift file's bytes.
- `scripts/ios/text-tables.mjs [--check]`: exit 0 when written or matching, 1 on drift, 2 when the JSON is not `grimoire-text-case` version 1.

### `user.sqlite`, Migration `0010_catalog_print_overlay`

```sql
CREATE TABLE catalog_print_overlay (
  print_id         TEXT PRIMARY KEY NOT NULL
                   CHECK (length(print_id) = 36 AND print_id = lower(print_id)),
  status           TEXT NOT NULL CHECK (status IN ('present', 'missing')),
  fetched_at       TEXT NOT NULL
                   CHECK (fetched_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'),
  has_nonfoil      INTEGER CHECK (has_nonfoil IS NULL OR has_nonfoil IN (0, 1)),
  has_foil         INTEGER CHECK (has_foil IS NULL OR has_foil IN (0, 1)),
  has_etched       INTEGER CHECK (has_etched IS NULL OR has_etched IN (0, 1)),
  price_usd        TEXT,
  price_usd_foil   TEXT,
  price_usd_etched TEXT,
  price_eur        TEXT,
  price_eur_foil   TEXT,
  price_tix        TEXT,
  image_status     TEXT,
  image_front      TEXT,
  image_back       TEXT,
  CHECK (
    (status = 'present' AND has_nonfoil IS NOT NULL AND has_foil IS NOT NULL AND has_etched IS NOT NULL)
    OR
    (status = 'missing' AND has_nonfoil IS NULL AND has_foil IS NULL AND has_etched IS NULL
      AND price_usd IS NULL AND price_usd_foil IS NULL AND price_usd_etched IS NULL
      AND price_eur IS NULL AND price_eur_foil IS NULL AND price_tix IS NULL
      AND image_status IS NULL AND image_front IS NULL AND image_back IS NULL)
  )
) STRICT, WITHOUT ROWID;

CREATE INDEX catalog_print_overlay_fetched_at ON catalog_print_overlay (fetched_at);
```

Prices are stored as the decimal text Scryfall sends after `Decimal` parsing succeeds; a string that does not parse is stored as `NULL`.

### `user.sqlite`, Migration `0011_catalog_refresh_runs`

```sql
CREATE TABLE catalog_refresh_runs (
  id          INTEGER PRIMARY KEY AUTOINCREMENT,
  trigger     TEXT NOT NULL CHECK (trigger IN ('schedule', 'manual', 'view')),
  started_at  TEXT NOT NULL,
  finished_at TEXT,
  outcome     TEXT CHECK (outcome IS NULL OR outcome IN ('completed', 'offline', 'rate_limited', 'failed', 'interrupted')),
  requested   INTEGER NOT NULL DEFAULT 0 CHECK (requested >= 0),
  updated     INTEGER NOT NULL DEFAULT 0 CHECK (updated >= 0),
  not_found   INTEGER NOT NULL DEFAULT 0 CHECK (not_found >= 0),
  CHECK ((finished_at IS NULL) = (outcome IS NULL))
) STRICT;
```

A row is inserted when a run starts and finished when it ends. At launch, an unfinished row (the app was killed) is finished as `interrupted`; that clean-up records no `refresh_done`, because no run ended in this process. The back-off survives a relaunch: at startup the refresher reads the newest finished row and, when its outcome is `rate_limited` or `failed`, backs off until its `finished_at` plus 1 hour.

### `user.sqlite`, Migration `0012_recent_card_views`

```sql
CREATE TABLE recent_card_views (
  oracle_id TEXT PRIMARY KEY NOT NULL
            CHECK (length(oracle_id) = 36 AND oracle_id = lower(oracle_id)),
  viewed_at TEXT NOT NULL
) STRICT, WITHOUT ROWID;

CREATE INDEX recent_card_views_viewed_at ON recent_card_views (viewed_at);
```

Upsert on view; after each upsert, rows beyond the 20 newest are deleted.

### Event Table

The authority is the `ios-application` requirement "Collection Usage Events"; repeated here for builders:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `catalog_search` | Results for a settled search text or filter change are shown | `surface` token: `search`, `quick_add`; `result_count` int; `query_length` int; `filter_count` int; `substring_matches` int; `duration_ms` int |
| `card_viewed` | Card detail opens | `source` token: `search`, `collection`, `quick_add`, `scan`; `print_count` int; `online` bool |
| `copy_added` | An add commits | `source` token: `search`, `quick_add`, `collection`, `scan`, `import`; `count` int; `finish` token: `nonfoil`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `finish_fell_back` bool |
| `copy_edited` | A group or copy edit commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int; `quantity_delta` int; `print_changed` bool; `finish_changed` bool; `condition_changed` bool; `notes_changed` bool |
| `copy_deleted` | A group or copy delete commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int |
| `undo` | An Undo answers | `source` token: `search`, `quick_add`, `collection`, `scan`; `removed` int; `changed` int; `missing` int |
| `collection_view_changed` | The collection's sort or filters change, or its search settles | `sort` token: `name`, `value`, `recent`; `filter_count` int; `searching` bool; `group_count` int |
| `refresh_done` | A refresh run ends | `trigger` token: `schedule`, `manual`, `view`; `outcome` token: `completed`, `offline`, `rate_limited`, `failed`, `interrupted`; `requested` int; `updated` int; `not_found` int; `batches` int; `duration_ms` int |
| `image_cache_cleared` | The reader clears the image cache | `removed_mb` int |

`copy_added` for a multi-identity `addBatch` (change 4) is recorded once with the total `count`, the first identity's finish and condition, and `finish_fell_back` false.

### App Strings

| Where | String |
| --- | --- |
| Collection title | "Collection" |
| Stat tiles | "Value", "Copies", "Unique Cards" |
| Value caption | Decision 12 |
| Search placeholder | "Search Your Collection" |
| Search status | "{n} of {total} groups match “{q}”." |
| Sort menu | "Sort", with "Name", "Highest Value", "Recently Added" |
| Filter sheet | "Filters": "Finish" (All, Nonfoil, Foil, Etched, and Unknown only when a group has it), "Condition" (All and the six labels), "Price" (All, Priced, No Price); "Done", "Clear Filters" |
| Group row | name; `{SET} #{number} · {Finish} · {Condition}`; notes; `×{n}`, which VoiceOver reads as "{n} copies" or "1 copy" (clarified 12/16/2026 by the orchestrator); the estimate or "No Price"; "Print Not In This Catalog" for an MTG group whose print id this catalog lacks; "No Printing" for an MTG group with no print id |
| Toolbar | "Quick Add" |
| Loading | "Loading your collection" |
| Empty | "No Cards Yet", "Add cards from Search.", action "Search Cards" (`CollectionEmptyState.swift`; changes 4 and 5 change it) |
| No matches | "No Matching Cards", "No groups match “{q}”.", action "Clear Search" |
| Error | "Couldn't Open Your Collection", actions "Try Again" and "Details" |
| Group detail | "Copies", "Unit Price", "Estimated Value", "Prices As Of", "Added {date}"; actions "Edit Group" (filled), "Add One More", "Card Details", "Delete Group" |
| Print not in this catalog | "This printing isn't in this catalog. Choose its printing to price it again.", filled action "Choose Printing" |
| No printing | "This copy has no printing. Choose its printing to price it.", filled action "Choose Printing" |
| Edit sheet | "Edit Group" / "Edit Copy"; "Printing", "Finish", "Condition", "Notes", "Copies"; "Save" (filled), "Cancel" |
| Delete group | "Delete {n} Copies Of {name}?" ("Delete 1 Copy Of {name}?"), "This removes them from your collection. It can't be undone." ("…removes it…" for one), "Delete", "Cancel" |
| Delete copy | "Delete This Copy?", "This removes it from your collection. It can't be undone.", "Delete", "Cancel" |
| Edit failed | "Couldn't save the changes to {name}. Try again." (no action), when an Edit Group, Edit Copy, or Choose Printing save fails unexpectedly; the sheet stays open with its input |
| Delete failed | "Couldn't delete {name}. Try again." (no action), when a confirmed Delete Group or Delete Copy fails unexpectedly |
| Finish no longer offered | "{SET} #{number} no longer has a {Finish} finish. Choose another finish.", under the edit sheet's Finish when the group's in-catalog print no longer offers its stored finish; no finish is preselected and Save waits for one |
| Add One More toast | "Added 1 {name} ({SET} #{number}). This group now has {n}." ("Added 1 {name}. This group now has {n}." without a set), action "Undo" |
| Search title, placeholder | "Search", "Search The Catalog" |
| Search row | name, mana cost, type line, "{n} Prints" ("1 Print"), "Owned: {n}" or "Not Owned" |
| Search idle | "Recently Viewed" list, or "Every Magic card, offline." |
| Search empty | "No Cards Found", "Nothing matches “{q}”. Check the spelling or clear the filters." |
| Search no match, filters only | "No Cards Found", "No cards match these filters." when the search has no text; Clear Filters stays in the filter sheet (clarified 12/16/2026 by the orchestrator) |
| Catalog unavailable | change 1's "The card catalog could not be opened. Reinstall Grimoire from Xcode." |
| Search filters | "Filters": "Set" (Any Set), "Rarity", "Colors" (W, U, B, R, G, C), "Card Type"; "Done", "Clear Filters" |
| Card detail | "Prints", "Prices as of {date}.", "Prices may be out of date.", "Scryfall no longer lists this printing.", "No Price", "Image not downloaded."; filled action "Add To Collection"; row button "Add One" (accessible name "Add One {SET} #{number}") |
| Add One toast | "Added 1 {name} ({SET} #{number}). You now own {n}.", action "Undo" |
| Add To Collection toast | "Added {count} {name} ({SET} #{number}). You now own {n}." (no action) |
| Add refused | "Couldn't add {name} ({SET} #{number}). Try again." (no action; replaces the toast under the same key), when Add One or Add To Collection is refused or fails. The form keeps its input in bounds (1 to 5,000 copies, notes cut at 255 code points), so this is for unexpected failures |
| Undo, removed | "Removed the copy of {name} ({SET} #{number})." |
| Undo, changed | "The copy of {name} ({SET} #{number}) was changed after it was added, so it was kept." |
| Undo, missing | "The copy of {name} ({SET} #{number}) is no longer in your collection." |
| Undo, error | "The copy of {name} ({SET} #{number}) could not be removed. Remove it from the collection." |
| Quick Add | title "Quick Add"; "Finish" (Print Default, Foil), "Condition", "Set" (Any Set); field "Card Name"; option `{name} · {SET} #{number}`, "({n} prints)", "Owned: {n}" / "Not Owned"; buttons "Add One", "Other Prints", "Full Form"; log heading "Added This Visit"; row `{name} · {SET} #{number} · {Finish} · {Condition}`, "Now {n} owned", "Undo"; after Undo "Removed", "Kept: changed since it was added", "Already removed" |
| Quick Add foil refusal | "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." |
| Quick Add search failed | "The card search failed. Press Return to try again." (adapts the web's sentence, which names Enter, to the phone's key), in the status line when the current text's card search fails; Return searches again |
| Quick Add no match | "No cards match “{q}”.", the web's sentence, in the status line when the current text's search answered with no options; the failed-search sentence takes its place when the search failed (clarified 12/16/2026 by the orchestrator) |
| Settings, refresh | "Refreshed today at {time}. {n} cards updated." / "Refreshed {date} at {time}. {n} cards updated.", "Never refreshed.", "Waiting for a network.", "Refreshing {done} of {total} cards.", "Couldn't refresh. Will try again after {time}.", "Scryfall asked Grimoire to slow down. Will try again after {time}."; button "Refresh Now"; "Next refresh after {time}". In these three "after {time}" strings, a time that is not today reads "after {date} at {time}" |
| Settings, storage | "Image Cache" ({size}), "Clear Image Cache" (destructive), confirmation "Clear Image Cache?", "Card images will download again when you view them.", "Clear", "Cancel" |

Finish labels: "Nonfoil", "Foil", "Etched", "Unknown". Dates use the medium style of `en-US` (`Dec 4, 2026`); times the short style.

## Interfaces Consumed (Change 1)

Used exactly as change 1's design gives them; nothing of change 1 is modified except the shared files named in the write set:

- `GrimoireData`: `Finish`, `Condition`, `Timestamp`, `Copy` (with `normalized()`), `CatalogManifest` (`seed.sourceUpdatedAt`), `CatalogPrices`, `CatalogCard`, `CatalogFace`, `CatalogPrint` (`availableFinishes`, `imageURL(_:back:)`), `CatalogImageSize`, `CatalogSet`, `CatalogSearchHit`, `CatalogStore` (`database`, `card(id:)`, `catalogPrint(id:)`, `catalogPrints(oracleID:)`, `catalogPrints(setCode:collectorNumber:)`, `set(code:)`, `existingPrintIDs(among:)`), `UserMigration`, `UserDatabaseMigrations.all`, `UserDatabase` (`writer`, `inMemory`).
- The `catalog.sqlite` schema version 1 (tables `oracle_cards`, `oracle_faces`, `prints`, `sets`, `symbols`, `oracle_search`) and the `copies` DDL of `0001_copies`.
- `GrimoireEvents`: `EventName`, `EventToken`, `EventPayload`, `UsageEvent`, `EventLog.record(_:)`, `EventLog.inMemory`.
- The app target: `AppModel` (`@MainActor @Observable`, owning `CatalogStore`, `UserDatabase`, `EventLog`, `CatalogState`), `RootTabView`, `AppTab`, `SettingsView`, and the generated design tokens and type styles under the identifiers change 1's Interfaces fix (the program names them `Color.grimoire.<name>`, `typeTitle` to `typeMicro`, and `Motion.fast`). This change adds no token.
- The print-link rule: no code clears a `catalog_print_id` because the catalog lacks it.
- The event contract test `scripts/ios/event-contract.test.mjs` and the `// payload:` comment convention.
- Migration block `0010`–`0019`.
- The requirements of the active change `collection-lookup-quick-add` ("Collection Search", "Owned Count Lookup", "Exact Add Undo") that this change's spec names. That change is `building`; it archives before this change claims (task 1.4), so the names resolve in the main specs.

- The migration list file change 1 names: `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift`, holding `UserDatabaseMigrations.all` (write set, shared).

## Interfaces Produced (For Changes 4 And 5)

### `GrimoireData`

```swift
// Overlay/
public enum PrintRefreshState: Sendable, Equatable { case base, refreshed(at: Date), missingOnScryfall(checkedAt: Date) }
public struct EffectivePrint: Sendable, Equatable, Identifiable {
    public var id: UUID { base.id }
    public let base: CatalogPrint                  // identity: name, set, number, Oracle id
    public let prices: CatalogPrices               // overlay's when applied, else base's
    public let availableFinishes: [Finish]         // nonfoil, foil, etched order; empty when none declared
    public let imageFront: URL?, imageBack: URL?
    public let pricesAsOf: Date
    public let refreshState: PrintRefreshState
    public var defaultFinish: Finish { get }       // first available, else .nonfoil
    public func offers(_ finish: Finish) -> Bool   // true for any concrete finish when none declared
    public func imageURL(_ size: CatalogImageSize, back: Bool = false) -> URL?
}
public final class EffectiveCatalog: Sendable {
    public init(catalog: CatalogStore?, user: UserDatabase?)  // nil catalog: every print resolves to nil; nil user: no overlay, bundled values
    public var catalog: CatalogStore? { get }
    public var isCatalogAvailable: Bool { get }
    public func existingPrintIDs(among ids: Set<UUID>) async throws -> Set<UUID>   // empty when unavailable
    public func print(id: UUID) async throws -> EffectivePrint?
    public func prints(ids: Set<UUID>) async throws -> [UUID: EffectivePrint]
    public func prints(oracleID: UUID) async throws -> [EffectivePrint]   // catalogPrints(oracleID:) order
}

// Search/
public struct CatalogSearchFilters: Sendable, Equatable {
    public var setCode: String?; public var rarities: Set<String>
    public var colors: Set<String>; public var types: [String]
    public init(setCode: String? = nil, rarities: Set<String> = [], colors: Set<String> = [], types: [String] = [])
    public var count: Int { get }
}
public struct CatalogSearchRow: Sendable, Equatable, Identifiable {
    public var id: UUID { oracleID }
    public let oracleID: UUID, name: String, manaCost: String?, typeLine: String?
    public let printCount: Int, representativePrintID: UUID
}
public struct CatalogSearchPage: Sendable, Equatable {
    public let rows: [CatalogSearchRow], hasMore: Bool, substringOnlyCount: Int   // rows in tier 3 on this page
}
public final class CatalogSearch: Sendable {
    public init(catalog: CatalogStore)
    public func search(text: String, filters: CatalogSearchFilters, limit: Int = 50, offset: Int = 0) async throws -> CatalogSearchPage
    public func printsBySetAndNumber(_ text: String) async throws -> [CatalogPrint]     // "m10 146"
    public func setOptions() async throws -> [CatalogSet]
    public func rarityOptions() async throws -> [String]
    public func typeOptions() async throws -> [String]
    public func symbols() async throws -> [String: String]                              // "{R}" → English
}
public final class RecentCardViews: Sendable {
    public init(user: UserDatabase, now: @escaping @Sendable () -> Date = { Date() })
    public func recordView(oracleID: UUID) async throws
    public func recent() async throws -> [UUID]                                         // newest first, at most 20
}

// Refresh/
public enum RefreshTrigger: String, Sendable { case schedule, manual, view }
public enum RefreshOutcome: String, Sendable { case completed, offline, rateLimited = "rate_limited", failed, interrupted }
public struct RefreshRunSummary: Sendable, Equatable {
    public let trigger: RefreshTrigger, outcome: RefreshOutcome
    public let requested: Int, updated: Int, notFound: Int, batches: Int
    public let startedAt: Date, finishedAt: Date
}
public enum RefreshStatus: Sendable, Equatable {
    case neverRefreshed
    case idle(lastCompleted: Date?, updated: Int, nextDue: Date?)
    case running(done: Int, total: Int)
    case waitingForNetwork
    case backingOff(until: Date, rateLimited: Bool)
}
public protocol ScryfallTransport: Sendable {
    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse)
}
public protocol NetworkStatus: Sendable {
    var isAvailable: Bool { get async }
    var isConstrained: Bool { get async }
    func changes() -> AsyncStream<Void>
}
public struct URLSessionScryfallTransport: ScryfallTransport {   // Refresh/URLSessionScryfallTransport.swift
    public init()                                       // ephemeral session, no cookies or URLCache, 30 s timeout (Decision 7)
    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse)
}
public struct OfflineScryfallTransport: ScryfallTransport {      // Refresh/OfflineScryfallTransport.swift
    public init()
    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse)   // always throws URLError(.notConnectedToInternet)
}
public final class SystemNetworkStatus: NetworkStatus, @unchecked Sendable {   // Refresh/SystemNetworkStatus.swift
    public init()   // one NWPathMonitor, started in init on a private serial queue and never reassigned;
                    // the latest path flags and the stream continuations live in a Mutex (Synchronization),
                    // so every read and write is serialized; that is what makes @unchecked Sendable sound
}
public struct FixedNetworkStatus: NetworkStatus {               // Refresh/FixedNetworkStatus.swift
    public init(available: Bool, constrained: Bool = false)    // changes() never yields
}
public actor CatalogRefresher {
    public init(catalog: EffectiveCatalog, user: UserDatabase, transport: any ScryfallTransport,
                network: any NetworkStatus, appVersion: String,
                now: @escaping @Sendable () -> Date = { Date() },
                sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) })
    public func appBecameActive() async                       // may start a schedule run
    public func appEnteredBackground()                        // cancels a run as interrupted
    public func stoppedRun() async -> RefreshRunSummary?      // the run the latest appEnteredBackground() stopped,
                                                              // once it has ended; nil when that call found none
    public func refreshNow() async -> RefreshRunSummary?      // manual; nil when nothing is due
    public func refresh(printIDs: Set<UUID>, trigger: RefreshTrigger) async   // view; due prints only, at the front
    public func lookAtCollection() async                      // sets nextDue again from the collection; sends nothing;
                                                              // no effect during a run or the back-off hour
    public var status: RefreshStatus { get }
    public func statusUpdates() -> AsyncStream<RefreshStatus>
    public func completedRuns() -> AsyncStream<RefreshRunSummary>   // the app records refresh_done
}

// Images/
public actor CardImageCache {
    public static func openDefault(transport: any ScryfallTransport, appVersion: String) throws -> CardImageCache
    public init(directory: URL, capBytes: Int64 = 314_572_800, trimToBytes: Int64 = 251_658_240,
                transport: any ScryfallTransport, appVersion: String,
                now: @escaping @Sendable () -> Date = { Date() })
    public func data(for url: URL) async -> Data?             // cache, else download; nil when unavailable
    public func cachedData(for url: URL) -> Data?             // never downloads
    public func totalBytes() -> Int64
    public func clear() -> Int64                              // bytes removed
}
```

### `GrimoireData`, Text

```swift
public enum TextCase {
    public static func lower(_ text: String) -> String        // TextCaseMapping.Downcase (lower.full)
    public static func lowerSimple(_ text: String) -> String  // Rune.ToLowerInvariant per scalar (lower.simple)
    public static func upper(_ text: String) -> String        // TextCaseMapping.Upcase (upper.full)
    public static func upperSimple(_ text: String) -> String  // Rune.ToUpperInvariant per scalar (upper.simple)
}
```

The contract is `src/contracts/text/case-v1.json` (Global Constraints) and the generator `scripts/ios/text-tables.mjs`; change 4 uses `TextCase.upper` for set codes.

### `GrimoireCollection`

```swift
public enum CopySource: String, Sendable, CaseIterable { case search, quickAdd = "quick_add", collection, scan, `import` }
public enum CopyIdentity: Sendable, Equatable { case print(UUID); case sameAs(copyID: UUID) }
public enum FinishChoice: Sendable, Equatable { case printDefault; case exactly(Finish); case preferred(Finish) }
public struct AddCopiesRequest: Sendable, Equatable {
    public init(identity: CopyIdentity, finish: FinishChoice = .printDefault, condition: Condition = .nearMint,
                notes: String? = nil, count: Int = 1, source: CopySource)
}
public struct AddCopiesResult: Sendable, Equatable {
    public let addedCopyIDs: [UUID]            // sorted by lower-case text
    public let group: CollectionGroup
    public let printCopyCount: Int?            // owner's copies of the print in any finish; nil without a print
    public let finish: Finish, finishFellBack: Bool
}
public enum GroupPrintState: Sendable, Equatable { case inCatalog, notInCatalog, noPrint, manual, catalogUnavailable }   // manual: game other than mtg
public enum ValuationStatus: String, Sendable { case priced, missingFinish = "missing_finish", missingPrice = "missing_price" }
public struct Valuation: Sendable, Equatable { public let status: ValuationStatus; public let unitPriceUSD, estimatedValueUSD: Decimal? }
public struct CollectionGroup: Sendable, Equatable, Identifiable {
    public var id: UUID { representativeID }
    public let representativeID: UUID, copies: [Copy]            // insertion order, then id
    public let game: String, name: String, setCode: String?, collectorNumber: String?
    public let catalogPrintID: UUID?, finish: Finish, condition: Condition, notes: String?
    public let print: EffectivePrint?, valuation: Valuation, newestInsertedAt: Date
    public var copyCount: Int { get }
    public var printState: GroupPrintState { get }
}
public struct CollectionTotals: Sendable, Equatable {
    public let copies: Int, groups: Int, priced: Int, missingFinish: Int, missingPrice: Int
    public let valueUSD: Decimal, oldestPriceDate: Date?
}
public enum CollectionSort: String, Sendable { case name, value, recent }
public enum PriceFilter: Sendable { case all, priced, noPrice }
public struct CollectionQuery: Sendable, Equatable {
    public var text: String; public var sort: CollectionSort
    public var finishes: Set<Finish>; public var conditions: Set<Condition>; public var price: PriceFilter
}
public struct CollectionSnapshot: Sendable, Equatable {
    public let groups: [CollectionGroup]       // after query
    public let totals: CollectionTotals        // whole collection
    public let matchingGroupCount: Int
}
public struct GroupChanges: Sendable, Equatable {
    public var printID: UUID?; public var finish: Finish?; public var condition: Condition?
    public var notes: String??; public var copies: Int?
}
public struct CopyChanges: Sendable, Equatable {
    public var printID: UUID?; public var finish: Finish?; public var condition: Condition?; public var notes: String??
}
public struct UndoOutcome: Sendable, Equatable { public let removed: Int, changed: Int, missing: Int }
public struct OwnedCount: Sendable, Equatable { public let copies: Int; public let byPrint: [UUID: Int] }
public enum CollectionError: Error, Equatable {
    case printNotFound, printRequired, finishNotOffered(Finish), unknownFinishNotAllowed
    case invalidCount, fieldTooLong(String), notFound, batchTooLarge, catalogUnavailable
}
public final class CollectionService: Sendable {
    public init(user: UserDatabase, catalog: EffectiveCatalog,
                now: @escaping @Sendable () -> Date = { Date() },
                newID: @escaping @Sendable () -> UUID = { UUID() })
    public func add(_ request: AddCopiesRequest) async throws -> AddCopiesResult
    public func addBatch(_ requests: [AddCopiesRequest]) async throws -> [AddCopiesResult]   // one transaction
    public func updateGroup(addressedCopyID: UUID, _ changes: GroupChanges) async throws -> CollectionGroup
    public func updateCopy(copyID: UUID, _ changes: CopyChanges) async throws -> CollectionGroup
    public func deleteGroup(addressedCopyID: UUID) async throws -> Int
    public func deleteCopy(copyID: UUID) async throws
    public func undoAdd(copyIDs: [UUID]) async throws -> UndoOutcome
    public func snapshot(_ query: CollectionQuery) async throws -> CollectionSnapshot
    public func group(containing copyID: UUID) async throws -> CollectionGroup?
    public func ownedCounts(oracleIDs: [UUID]) async throws -> [UUID: OwnedCount]
    public func printCount(printID: UUID) async throws -> Int
    public func changes() -> AsyncStream<Void>    // after each commit to copies or the overlay
}
public enum USDFormat { public static func string(_ value: Decimal) -> String }   // "$1,234.56", half up
```

### `GrimoireEvents`

`CollectionEvents.swift`: `CatalogSearched` (event name `catalog_search`; the struct is named apart from `GrimoireData`'s `CatalogSearch` class), `CardViewed`, `CopyAdded`, `CopyEdited`, `CopyDeleted`, `Undo`, `CollectionViewChanged`, `RefreshDone`, `ImageCacheCleared`, each a `UsageEvent` with the Event Table's name and payload, and the token enums nested in them (`CopyAdded.Source` has all five sources; `CopyAdded.Source.imported`, token `import`).

### App Target

- `ToastCenter` and `ToastHost` in `src/ios/Grimoire/Components/` (Decision 17).
- `CardImageView(url:placeholderName:)` in `src/ios/Grimoire/Components/`, aspect-fit and never cropped.
- `AppModel` gains the members change 1 names: `effectiveCatalog: EffectiveCatalog?`, `collection: CollectionService?`, `catalogSearch: CatalogSearch?`, `refresher: CatalogRefresher?`, `images: CardImageCache?`, and `toasts: ToastCenter` (Decision 19), plus `let networkStatus: any NetworkStatus`, the instance passed to the refresher, which change 5's Scan screen reads.
- `AppModel` reads `appVersion` for the refresher and image cache (the `User-Agent` of Decision 7) from the app bundle's `CFBundleShortVersionString`, set from `MARKETING_VERSION`; it is not an init parameter.
- `AppModel.init` gains three trailing parameters with defaults after change 1's, so change 1's callers compile unchanged:

```swift
init(catalog: () throws -> CatalogStore = { try .bundled() },
     userDatabase: () throws -> UserDatabase = { try .openDefault() },
     eventLog: () throws -> EventLog,
     uiTesting: Bool = false,
     exportDirectory: URL = FileManager.default.temporaryDirectory,
     refreshTransport: any ScryfallTransport = URLSessionScryfallTransport(),   // refresher and image cache
     networkStatus: any NetworkStatus = SystemNetworkStatus(),
     imageDirectory: URL? = nil)                                               // nil: Library/Caches/Grimoire/CardImages/
```

## Risks / Trade-offs

- **The web's own casing varies with the host.** macOS and CI load ICU; production runs in invariant mode. They differ for recent letters (U+A7CB, U+1C89) and for one old one in upper case: production's `Upcase("ſ")` is `ſ`, while the Mac and CI give `S`. So the web's Name order, search, and set-code upper-casing can differ across its own hosts for those letters (the reviewer's run found 57 one-sided scalars and no scalar mapped differently by both sides). The table follows production (Decision 22); the .NET check tolerates one-sided scalars at or above U+0250 and U+017F's upper case, and stays exact for everything both sides map and for `TextCaseMapping`'s own overrides. The phone matches production, not the developer's Mac.
- **The first network code in the app.** A bug could hammer Scryfall. One limiter, one in-flight request, the 600 ms spacing, the back-off hour, and the per-print 24-hour rule are each tested with an injected clock; the transport is a protocol, so no test touches the network.
- **Scryfall sees which prints the owner holds.** Print ids only, no account or device value, and only for refresh, which the owner decided. `docs/architecture.md` says so.
- **Search differs from the web.** No typo tolerance; the web also drops stop words and, for queries of 3 or more tokens, needs only n−1 of them to match, where the phone needs every token (Open Questions 1). The substring match ignores case for ASCII letters only. Prefix and contiguous-substring matches are the web's.
- **In-memory grouping at scale.** Above 25,000 copies the snapshot slows; the gate test measures it, and the import cap keeps a collection near that size.
- **`updated_at` moves up to a second ahead** for an edit within a second of its add, as on the web. Nothing displays `updated_at`.
- **Overlay rows outlive their usefulness** until the next run deletes them; the override rule ignores them meanwhile.
- **Shared files.** `AppModel.swift`, `RootTabView.swift`, `SettingsView.swift`, `ShellTests.swift`, and the migration list are change 1's files. `AGENTS.md` is shared with `add-collection-backup-format` (change 2), which makes the same one-line layout edit (its task 9.4); whichever change lands first makes it, and the other finds it present and leaves it. Changes 4 and 5 build after this change merges (change 5 then adds one `AppModel` member), so no `building` change edits them alongside this one; each edit here is additive, and the branch merges `main` first (Parallel Changes).
- **Low Data Mode and cellular.** Automatic runs skip Low Data Mode but use cellular; about 7 MB for a 1,200-print run. Open Questions 4.

## Review Focus

- **The rules match the web.** Grouping key, representative, resize, finish availability and `unknown`, normalization, the valuation table and fallbacks, totals, both orders, the `updated_at` invariant, Undo's untouched-copy rule, and every copied string, against `collection-management`, `catalog-management`, `collection-lookup-quick-add`, and the backend rule classes named in Context.
- **Refresh is polite and bounded.** 75 ids, one in flight, 600 ms spacing, the back-off hour over every trigger, the 24-hour and 7-day due rules, only catalog-held ids requested, the headers, and no personal value in any request.
- **Refresh never changes a copy.** Not on success, not on `not_found`.
- **The override rule.** An overlay older than the catalog's source date never applies; nulls in an applied overlay mean no price.
- **Migrations** create only this change's tables, match the DDL here, and never alter `copies` or `app_state`.
- **No free text in events.** Each payload against the Event Table; the contract test passes.
- **The write set** names every path the tasks touch, overlaps no `building` change's owned path, and yields `CollectionEmptyState.swift`.
- **Docs describe only what exists:** the app now makes network requests, to Scryfall only.

## Open Questions

Each has a default this design uses; the owner confirms or changes it at approval (task 1.3).

1. **Typo-tolerant and partial-token search.** The web matches bounded misspellings, drops stop words, and for 3 or more tokens needs only n−1 of them; the phone does prefix and substring only and needs every token. Default: ship without; revisit if the event log shows many zero-result searches.
2. **Keyword filter and legalities.** The catalog holds both; the UX design shows neither. Default: leave both out of this change.
3. **Image cache cap.** Default 300 MB, trimmed to 240 MB, with no setting to change it.
4. **Refresh on cellular.** Default: automatic runs use cellular but skip Low Data Mode.
5. **Recently Added on the web** (UX open question 6). Default: phone only; `collection_view_changed` measures its use.
6. **A print Scryfall drops.** Default: keep the copies' links and base values and mark the print "Scryfall no longer lists this printing." (Decision 10). Nothing ever unlinks a copy.
7. **Quick Add settings across visits.** Default: kept in `UserDefaults` until changed.
8. **The empty Collection's action before scanning exists.** Default: "Search Cards"; change 5 changes it to "Scan Cards".
9. **Oracle-level refresh.** Default: Oracle text, type line, and legalities wait for the next build; only print-level values refresh.

## Owner Approval

The Repository Owner approved the plan on 12/8/2026 on the plan approval page (version 2), with no changes. Open Questions 1 to 9 keep their defaults as written.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent subagent plan reviewer, via the coordinator | Six material, nine minor. Material: (1) print ids the catalog lacks were due every run, because each run purged their overlay rows; (2) editing a not-in-catalog group forced a new print, against change 1's "Print Links Kept As Written"; (3) the back-off hour covered only automatic runs; (4) the substring match ran only when the prefix search was empty, so `bolt` missed Thunderbolt; (5) card detail's price rules had no test; (6) an unavailable catalog could not build `CollectionService`. Minor: `CatalogSearch` named both a class and an event struct; `.sameAs` field rule and Add One More on refused groups; the `updated_at` guard missed GRDB record calls; groups 4 and 5 under-tiered; change 5's dependency misstated; Add To Collection invented a reset rule instead of locking the print; `CopyValidator` unwanted by change 4; the proposal overstated refresh, and several recording points lacked tests; the UX reference pointed at a scratch document, and lower-casing was unspecified. Checked and fine: valuation, sort orders, owned counts, Quick Add strings, change 1 interface use, migrations, and Scryfall etiquette | All applied. (1) Due prints are intersected with `existingPrintIDs(among:)` (Decisions 8, the Scryfall table, the spec, task 5.4). (2) Decision 13's print-state rules: no-print groups need a print; not-in-catalog and catalog-unavailable groups edit condition, notes, and copies keeping the id and finish, refuse a finish change, and may choose a print (spec, task 7.2). (3) The hour covers `schedule`, `view`, and `manual`; Settings shows the try-again time and disables Refresh Now (Decision 7, spec scenario, tasks 5.4 and 9.4). (4) Substring matches always join from 3 code points, ranked after prefix matches; event key `substring_matches` int (Decision 3, spec, task 3.2). (5) Task 10.2 `CardDetailModelTests`; the spec names the oldest price date among the prints shown. (6) `EffectiveCatalog` takes an optional catalog; `AppModel` members are optional per store, typed in Decision 19, following change 1's App Model block (task 9.1). Minors: event struct `CatalogSearched`; `.sameAs` copies all eight fields and is refused on `unknown` and print-less groups, which hide Add One More; task 7.3 covers GRDB record calls; groups 4 and 5 at T3; Decision 1 says change 5 waits for this change; Add To Collection is locked to one print; `CopyValidator` dropped; the proposal and spec say refresh covers prices, finishes, and image links and "successfully fetched", with recording-point tests in tasks 9.4, 10.2, 11.1, and 11.2; Context states the UX rules inline, and `TextCase.lower` is specified (Decision 11, task 6.4). Coordinator follow-ups: refresh hooks into change 1's `sceneBecameActive()` and `sceneEnteredBackground()`, so a cold start triggers one run (Decision 8, task 9.1); change 5 only reads `AppModel` (Decision 1, Risks); the migration list file is change 1's `UserDatabaseMigrations.swift`, closing the former Open Question 9 |
| Plan 2 (12/8/2026) | Same reviewer, via the coordinator | All six round-1 fixes verified. One material: card detail had no price source when the user database failed, because `EffectiveCatalog` required it. Minor (7): change 5 adds one `AppModel` member; catalog-unavailable edit rules were not stated apart from not-in-catalog; back-off was lost on relaunch; collection search did not trim before the cap; the web's stop words and n−1 token rule were unnamed, and the spec's substring sentence lacked ASCII-only case; the proposal status lacked the `collection-lookup-quick-add` gate; text slips ("groups 2 to 12", "changes 5 calls it"). Cross-change (3): the UI test switch is change 1's; "import" in the add path was ambiguous with backup restore; the case table needed one owner | `EffectiveCatalog.init(catalog:user:)` takes an optional user database (nil: bundled values, no overlay); `effectiveCatalog` is nil only when both stores failed; tasks 9.1 and 10.2 test bundled prices and nothing to add. Decision 1 and Risks say change 5 adds one member after this change merges. Decision 13, the spec, and task 7.2 split the rules: not in catalog allows a finish change only with a new valid print; catalog unavailable allows condition, notes, and copies on every group (print-less included) and refuses print (`catalogUnavailable`) and finish (`printRequired`) changes. Back-off derived at startup from the newest finished run row (task 5.4). Collection search trims, then caps at 200. Risks and Open Questions 1 name stop words and n−1 tokens; the spec says ASCII-only. Proposal and tasks status name both archive gates; text fixed. Decision 19 extends change 1's `GRIMOIRE_UI_TESTING` through `AppModel` init options set in `GrimoireApp.swift` (now shared); cold launch records nothing new, so "Events 3" stays and task 11.4 asserts it. The add path says ManaBox import; backup restores follow the phone's backup requirements. Decision 22 (coordinator's ruling): this change owns `src/contracts/text/case-v1.json`, its .NET contract test, `scripts/ios/text-tables.mjs` with its drift check, and `TextCase` in `GrimoireData`; new requirement "Web Text Case Table For The Phone", task 6.4, write set, and Interfaces updated |
| Plan 3 (12/8/2026) | Same reviewer, via the coordinator | All round-2 fixes verified. Two material: (1) the web's casing follows the host's ICU (macOS, CI's ICU 74, production's Alpine), so an exact table check fails on some host, and the `unicode` field had no .NET source; (2) the UI test options had no interfaces or tasks. Minor (5): the write variable broke the repo's `GRIMOIRE_<SUBJECT>_WRITE` pattern; JSON-versus-bytes comparison unstated; group 6 lacked the .NET test and format gate; offline `view` triggers and launch clean-up of an unfinished run did not say whether they record `refresh_done`; `AGENTS.md` needed the `src/contracts/` layout line | Decision 22: the table is written on the production image's .NET (the `publish` stage SDK with the `runtime` image's globalization mode) by a one-off `docker run`; the test compares parsed JSON, exact where both the file and the host map a scalar, tolerant where only one side does (never below U+0250), and exact for `TextCaseMapping`'s own overrides; `unicode` field dropped; spec requirement reworded with a newer-ICU scenario; a Risks bullet names the web's host-dependent casing. `URLSessionScryfallTransport`, `OfflineScryfallTransport`, `SystemNetworkStatus`, and `FixedNetworkStatus` in `GrimoireData/Refresh/` and the `AppModel.init` signature with defaults added to Interfaces Produced, created in tasks 5.4 and 9.1. `GRIMOIRE_TEXT_CASE_WRITE`; group 6 runs `pnpm validate`; Decision 8 and the run-row note say an offline `view` request and launch clean-up record nothing; `AGENTS.md` shared with change 2's identical line (task 12.5) |
| Plan 4 (12/8/2026) | Same reviewer, via the coordinator | M2 and all five round-3 minors verified. Two material in the M1 fix: (1) "nothing below U+0250 tolerated" fails on every ICU host, because ICU upper-cases U+017F `ſ` to `S` while production's invariant mode (its runtime stage has no `icu-libs`) and `TextCaseMapping`'s SpecialCasing table leave it; (2) the writer command did not run under Microsoft.Testing.Platform. Minor (2): `SystemNetworkStatus` was not soundly `Sendable`; `appVersion`'s source for the refresher and image cache was unstated | Coordinator's ruling: Docker dropped; the table is written on the host with the `global.json` SDK and `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true`, which reproduces production because production has no ICU, with a note to revisit if the runtime image adds `icu-libs`. U+017F's upper case is the one allowed one-sided entry below U+0250 (Decision 22, the spec, task 6.4 with test cases, `TextCase` test `ſ` to `ſ`); the Risks bullet names it. Writer command `GRIMOIRE_TEXT_CASE_WRITE=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true dotnet test --project tests/Grimoire.Server.Tests -c Release --filter-class Grimoire.Server.Tests.Contracts.TextCaseContractTests` in Decision 22, task 6.4, and task 12.3. `SystemNetworkStatus` is `@unchecked Sendable` with its monitor on a private serial queue and state in a `Mutex`; `AppModel` reads `appVersion` from `CFBundleShortVersionString` |
| Plan 5 (12/8/2026) | Same reviewer, via the coordinator | Invariant mode and all round-4 fixes verified. One material: `Rune.ToLowerInvariant(U+0130)` returns U+0130 unchanged in both globalization modes (and `ToUpperInvariant(U+0131)` returns U+0131), but task 6.4 said `lowerSimple` gives `i` and the format example gave U+0130 a `simple` of 105. With that fixed, the reviewer reported no other material findings | Task 6.4(c): `lowerSimple` leaves `İ` unchanged, and `ı` upper-cases to `I` while `upperSimple` leaves it. Format example: U+0130's `simple` is 304, and the format notes `simple` is the scalar itself when only the full mapping differs. Decision 11's lower-casing note says `ToLowerInvariant` leaves U+0130 unchanged and `ToUpperInvariant` leaves U+0131. Searched the change: nothing else claims a simple mapping for U+0130 or U+0131 |
| Plan 6 (12/8/2026) | Program zoom-out review, via the coordinator | Cross-change note: `GrimoireCollection` uses GRDB directly, but change 1's package graph let it depend only on `GrimoireData`. Fixed in change 1 (its Decision 3 now declares GRDB for `GrimoireCollection`; its task 5.2 pins it). No further material findings | Decision 2 says change 1 already declares the GRDB product for `GrimoireCollection`, so its sources `import GRDB` explicitly and this change still makes no `Package.swift` change |
| Plan 7 (12/8/2026) | Program zoom-out confirmation, via the coordinator | Cross-change (2): the case-table rule applied to the whole phone, though change 5's recognizer deliberately mirrors the lab's Python casing with Swift's own; change 5's Scan screen had no network status to read from `AppModel` | The spec requirement and Decision 22 scope the rule to the collection, catalog, and import code (name order, search, set codes, ManaBox keys) and put code that mirrors the recognition lab's casing outside it; Decision 11's note says "in this code". `AppModel` gains `let networkStatus: any NetworkStatus`, the refresher's instance (Decision 19, Interfaces Produced, task 9.1) |
| Whole change 1 (12/16/2026) | Six independent reviewers across `main...cfe25a19` at T3 (Full Layered Pass, each with a depth area: data and search; refresh and images; collection rules and the case table; events and the app model; views and strings; governance, fidelity, and `openspec-verify-change`), plus one verifier | 2 material, both confirmed by the verifier's own probes: (M1) the refresh loop built a batch from a copy of the run taken before `checkNetwork()`'s suspension while removing from the live queue, so a card viewed during that read was dropped and three collection prints were sent twice; (M2, raised by 2 of 6) Refresh Now stayed off after cards were added, because nothing recomputed the next due time outside a run. Minor (about 30, three raised by 3 of 6 and four by 2 of 6): refreshed image links trusted on any host; device `Accept-Language`; due lists computed before awaits; unit tests building `AppModel` with the real transport; filter-only browse cost; set codes and collection search through system or full case data; the Name order not the web's list order; `refresh_done(interrupted)` after the background flush; `copy_edited` counts on a merge; late detail reads; strings, touch targets, and Quick Add parity; group detail's missing image; stale design text; an untested offline image state; an unbounded test wait | Every item fixed (Build Record, "Whole-change review fixes, round 1, part A" and "part B"); `Copy.swift` and `CatalogStore.swift` joined the shared write set by claim commits on `main`. Change 4's design naming `Source.import` (should be `.imported`) is outside this write set and reported to the program coordinator |
| Whole change 2 (12/16/2026) | The same six reviewers, confirmation over `cfe25a19..c3249a75` | None. Minor (4): Decision 19 still said the `ShellTests.swift` edit drops placeholder checks; Quick Add's owned counts had no read counter; the transport followed redirects to any host; the architecture's Card images bullet omitted group detail; plus a full Highest Value tie falling to the id and a misplaced doc comment | All fixed in 27f154a1 (Build Record, "Whole-change review fixes, round 1, confirmation") |
| Whole change 3 (12/16/2026) | Reviewer 2, confirmation over `c3249a75..27f154a1` | None. Minor (1, accepted): the redirect test checks the rule and the delegate's type, not a real 3xx through a stub `URLProtocol` | **Closed: no further material findings.** T3: human approval required for the migrations `0010` to `0012`, the overlay and run-row deletes, the image cache's eviction and Clear, copy edit and delete, and the app's first network peer; the owner's approval at merge covers it |

## Build Record

The builder records here: the performance measures (simulator and device), the image cache size after a week of use, the first real refresh run's request count and duration, and each acceptance result.

- **Migrations, overlay, and effective prints (group 2, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `OverlayMigrationTests` failed first (no `catalog_print_overlay` table, and every refusal case failed its CHECK-code expectation), then passed; the `0010` to `0012` DDL in the migration files equals Global Constraints' character for character. `EffectiveCatalogTests` failed first (no `EffectiveCatalog` to compile against), then passed. `GrimoireDataTests`: 68 tests in 12 suites before the group, 80 in 13 after task 2.1, and 95 in 14 after task 2.2, all passing. `pnpm ios:test` passed all seven test bundles, 195 of 195 tests (168 before the group): `GrimoireTests` 38, `GrimoireUITests` 9, `GrimoireDataTests` 95, `GrimoireEventsTests` 50, and `GrimoireCollectionTests`, `GrimoirePortabilityTests`, and `GrimoireRecognitionTests` 1 each. Checks for each group 2 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757; `pnpm check:write-set` inside the declared set.
- **Group 2 review fixes (12/15/2026).** The review closed with no material findings; two minors were fixed. `EffectiveCatalog` gained an internal `init(catalog:user:chunkSize:)` (the public `init(catalog:user:)` passes 500), and a test with a chunk size of 7 traces both connections and sees 20 ids read as statements of 7, 7, and 6 placeholders on each database. A fixture with an unreadable `source_updated_at` shows an overlay fetched before the usual source date applying and an unrefreshed print dated the distant past. `GrimoireDataTests` 97 tests in 14 suites; `pnpm ios:test` passed, 197 of 197; `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757.
- **Catalog search (group 3, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `CatalogSearchTests`, `SearchOptionsTests`, and `RecentCardViewsTests` each failed first (no `CatalogSearch`, `SearchOptions`, or `RecentCardViews` to compile against), then passed. The fixture's names are invented, so the task's Lightning Bolt and Thunderbolt case uses Lissom Bolt (a word starting with `bolt`) and Zarnbolt (`bolt` only inside a word), with Boltcaller Rite (a name starting with `bolt`) ahead of both. `GrimoireDataTests`: 97 tests in 14 suites before the group, 119 in 15 after task 3.2, 124 in 16 after task 3.3, and 127 in 17 after task 3.4. Search performance (task 3.5, the bundled catalog, run inside `pnpm ios:test` beside the other suites): the first search after the catalog opens, two-token prefix `li bo` (6 cards), took 40 ms; `of th`, whose first page is full (1,365 cards match), took 237 ms; both under the 500 ms simulator gate. `pnpm ios:test` passed all seven test bundles, 228 of 228 tests (197 before the group): `GrimoireTests` 39, `GrimoireUITests` 9, `GrimoireDataTests` 127, `GrimoireEventsTests` 50, and `GrimoireCollectionTests`, `GrimoirePortabilityTests`, and `GrimoireRecognitionTests` 1 each. Checks for each group 3 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757; `pnpm check:write-set` inside the declared set.
- **Group 3 review fixes (12/15/2026).** The review closed with no material findings; four minors were fixed, each new test failing first. A search text holding U+0000 now matches nothing, as the web's `CatalogSearchProductRule.IsStorable`, where SQLite's LIKE would have stopped at the NUL and matched every name. A repeat view in the same second, or with the clock set back, is stored one second after the newest other view, so it still comes first. The fixture gained a memorabilia-only card, an `art_series`-layout print in an ordinary set, a token print with a real type line (which appears), a set with no print, and an undated set; each special-print test and the backslash-escape test fail when their rule is removed. `typeOptions()` leaves out `art_series`-layout cards as the web's `FilterTypeLinesSql` does, and `setOptions()` lists only sets with a print, undated first, as the web's filter options. `CatalogSearchFilters`' public init is in Interfaces Produced. `GrimoireDataTests` 131 tests in 17 suites; `pnpm ios:test` passed, 232 of 232 (search times 37 ms and 234 ms); `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757.
- **Image cache (group 4, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `CardImageCacheTests` failed first (no `ScryfallTransport` or `CardImageCache` to compile against), then passed. `Refresh/ScryfallTransport.swift` holds only the protocol; group 5 builds the transports. Coordinator answers applied: an image request is a `GET` with only `User-Agent: Grimoire-iOS/<version>` and a 30 s timeout; "not an image" is a body without a JPEG or PNG signature, remembered 10 minutes like a 404, while server and connection errors are not remembered; the 50 MB decoded-image memory belongs to the app's `CardImageView` (task 9.3), not `GrimoireData`. Beyond the task's cases: a URL without an extension, a PNG body, a `503` and a connection error not remembered, the just-written file kept when it alone passes the cap or carries the oldest date, and the default folder `Grimoire/CardImages/` under a given caches folder. Mutation checks: with the 4-download limit raised to 100 the concurrency test fails (its first version, whose calls let go once 4 were in flight, did not, and was fixed), and with the just-written file no longer spared both keep tests fail. `GrimoireDataTests`: 131 tests in 17 suites before the group, 149 in 18 after. `pnpm ios:test` passed all seven test bundles, 250 of 250 tests (232 before the group): `GrimoireTests` 39, `GrimoireUITests` 9, `GrimoireDataTests` 149, `GrimoireEventsTests` 50, and `GrimoireCollectionTests`, `GrimoirePortabilityTests`, and `GrimoireRecognitionTests` 1 each. Checks for the group 4 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757; `pnpm check:write-set` inside the declared set.
- **Group 4 review fixes (12/15/2026).** The review closed with no material findings; two minors were fixed. Two tests with a transport that holds each call until released: two concurrent reads of one URL send 2 requests and count the file's size once, failing when the write no longer subtracts the replaced file's size; a fifth call queued for a slot behind a fetch of its URL reads the stored file with no request, failing when the re-check after a slot is granted is removed. A comment says a task cancelled while queued still waits for its slot. `GrimoireDataTests` 151 tests in 18 suites; `pnpm ios:test` passed, 252 of 252; `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757; `pnpm check:write-set` inside the declared set.
- **Scryfall client and refresher (group 5, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `ScryfallClientTests`, `RateLimiterTests`, and `CatalogRefresherTests` each failed first (no `ScryfallClient`, `RateLimiter`, or `CatalogRefresher` and its types to compile against), then passed. The fixtures are invented cards as string constants. The more-than-75-ids precondition is checked through `ScryfallClient.isValidBatch` on the simulator and by an exit test that runs only under `swift test` on macOS, since exit tests do not run on iOS. Mutation checks, each failing at least one refresher test and then restored: requesting prints the catalog lacks, ignoring the back-off hour for `view` (both of its checks), a 24-hour rule for `missing` rows, no purge at a run's start, no run-row cap, no launch clean-up, a `schedule` run in Low Data Mode, a second `429` retried, and storing a batch answered after the run stopped; with the one-in-flight gate removed the limiter test fails. Choices the design leaves to the build: a run that cannot write its rows ends `failed`; a batch answered after the run was stopped (background or a network-loss notice) is not stored, while every batch answered before is; Refresh Now runs in Low Data Mode and, like a `view`, starts no run while the network is unavailable; `RefreshStatus.idle` has a nil `lastCompleted` when no run has completed but a collection print is known, and `nextDue` at or before now means a print is due now; `neverRefreshed` means no completed run and no known collection print. As the design words the purge, an overlay row fetched exactly at the catalog's source date is neither applied nor deleted; a test pins it. `grep -rn "URLSession.shared" src/ios/Packages` finds nothing. `GrimoireDataTests`: 151 tests in 18 suites before the group, 168 in 20 after task 5.3, and 196 in 21 after task 5.4. `pnpm ios:test` passed all seven test bundles, 297 of 297 tests (252 before the group): `GrimoireTests` 39, `GrimoireUITests` 9, `GrimoireDataTests` 196, `GrimoireEventsTests` 50, and `GrimoireCollectionTests`, `GrimoirePortabilityTests`, and `GrimoireRecognitionTests` 1 each. Checks for each group 5 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757; `pnpm check:write-set` inside the declared set.
- **Group 5 review fixes (12/15/2026).** The review found one material finding and five minors; all are fixed, and each new test failed first. Material: a `view` request arriving while a run finished joined its queue and was lost. `finish` now marks the run closing at once and keeps any prints left in its queue; prints viewed while a run is stopping or finishing start a follow-up `view` run once it ends, under the usual back-off, network, and background rules. A test pauses the finish write (an internal test hook), views three prints, and sees them sent in a `view` run. Minors: the `schedule` path now looks at the collection before the network and Low Data Mode, so `nextDue` is nil only when the collection holds no print the catalog has; an activation or network return while a run is stopping now starts a `schedule` run when it ends; the end of a back-off hour is published to `statusUpdates()` listeners through the injected sleep, for a run's back-off and one derived at launch; `refresh(printIDs:trigger:)` and `refreshNow()` start nothing after `appEnteredBackground()` until `appBecameActive()`; a comment now says a write already under way completes. Tests strengthened: the limiter spaces from the previous request's start (a 400 ms request is followed by a 200 ms wait), and a `missing` row is not requested at 6 days 23 hours. The test clock now parks a sleep over 600 s until the test moves it past its end. A network-loss test that could release its held request before the stop was seen now waits for the stop. Mutation checks: dropping the closing guard and the leftover-queue capture fails the late-view test; not scheduling the timer on subscription fails the launch back-off test. For group 9: both never-refreshed forms, `neverRefreshed` and `idle` with a nil `lastCompleted`, show "Never refreshed.". `GrimoireDataTests` 203 tests in 21 suites (204 under `swift test` on macOS, with the exit test); `pnpm ios:test` passed, 304 of 304; `pnpm check:naming` no hits; `pnpm test:scripts` 757 of 757; `pnpm check:write-set` inside the declared set.
- **Shared case table (group 6, task 6.4, 12/15/2026).** .NET SDK 11.0.101 (`global.json`). `TextCaseContractTests` failed first: with no `src/contracts/text/case-v1.json`, its committed-table test could not read the file, while its hand-made cases already behaved as task 6.4 asks (a wrong U+0130 entry, a file missing U+00C0's lower entry, a file missing a SpecialCasing upper entry such as U+FB01, and a one-sided entry below U+0250 other than U+017F's upper case each fail; a file missing only U+017F's upper entry on an ICU host, simulated where the host is invariant, and a file missing U+A7CB's lower entry pass, each counted as tolerated). The writer, which refuses to write unless `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT` is `true` or `1`, then wrote the table with `GRIMOIRE_TEXT_CASE_WRITE=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true dotnet test --project tests/Grimoire.Server.Tests -c Release --filter-class Grimoire.Server.Tests.Contracts.TextCaseContractTests`: 1,460 lower and 1,551 upper entries, of which 1 lower (U+0130) and 103 upper (`TextCaseMapping`'s SpecialCasing table with U+0131) have a full mapping other than their simple one. Without the variable the class passes 14 of 14 on the Mac with ICU, tolerating 57 one-sided entries (U+017F's upper case and 56 from U+A7CE to U+16ED3; U+A7CB is mapped on both sides by .NET 11), and 14 of 14 in invariant mode with none. `scripts/ios/text-tables.test.mjs` failed first (no generator), then passed 18 of 18; `pnpm test:scripts` takes it up through its `scripts/*/**/*.test.mjs` glob with no `package.json` change (757 tests before, 775 after). `TextCaseTables.generated.swift` (681 lines, 58,563 bytes) holds each table as sorted `[UInt32]` arrays of scalars and simple mappings, plus the expansions with `[Int]` start offsets; `TextCase` finds a scalar by binary search. The file type-checks in 0.14 s and compiles optimized in 0.35 s on its own. `TextCaseTests` failed first (no `TextCase`), then passed 11 of 11. `pnpm validate` passed (`dotnet format --verify-no-changes`, and `Grimoire.Server.Tests` 459 of 459).
- **Grouping, valuation, and order (group 6, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `ValuationTests`, `GroupingTests`, `OrderingTests`, and `SnapshotTests` each failed first (no `Valuation`, `CollectionGroup`, `Ordering`, or `CollectionService` to compile against), then passed. `OrderingTests` holds the web's `CollectionRuleTests` value-order and identity-key cases. Choices the design leaves to the build: groups that tie on every ordered field (they differ only in game or print id) come in representative id order; grouping compares text by UTF-8 bytes, so a precomposed and a decomposed letter are separate groups; a pokemon copy with no catalog is `catalogUnavailable`, which Decision 13's catalog-unavailable rules cover for every group; `changes()` yields after each commit with a burst held as one, and the 100 ms debounce belongs to its caller; `CollectionQuery` has a public init with every field defaulted. `catalog_print_overlay` is a `WITHOUT ROWID` table, whose changes SQLite's update hook does not report, so a GRDB observation of it never fired (the overlay case of `changes()` timed out); `CatalogRefresher` now calls `notifyChanges(in:)` for the overlay in its batch and purge writes, and a new refresher test that failed first sees the purge and both batches. The snapshot reads copies column by column rather than through `Copy`'s Codable decoding, a test checks the two read the same copies, and a row with an impossible timestamp fails the snapshot. Snapshot performance (task 6.7; 25,000 copies over 5,000 prints in 15,000 groups, run inside `pnpm ios:test` beside the other suites): 1.13 s by name and 0.83 s for a search sorted by value, both under the 3 s simulator gate (on macOS, `swift test` gives 1.24 s in Debug and 0.49 s in Release); not yet measured on a device. `GrimoireCollectionTests`: 1 test before the group, 43 in 6 suites after; `GrimoireDataTests` 215 in 22 suites (203 before, plus `TextCaseTests` 11 and the refresher test). `pnpm ios:test` passed all seven test bundles, 358 of 358 tests (304 before the group): `GrimoireTests` 39, `GrimoireUITests` 9, `GrimoireDataTests` 215, `GrimoireEventsTests` 50, `GrimoireCollectionTests` 43, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. Checks for each group 6 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set; `pnpm ios:test` and `pnpm validate` each ran once, on the tree holding both commits.
- **Group 6 review fixes (12/15/2026).** The review closed with no material findings; three minors were fixed. Decision 11 now names `DatabaseRegionObservation`, the caller's 100 ms debounce, and the `notifyChanges(in:)` duty of every `catalog_print_overlay` writer, and task 11.1 tests the debounce. The writer also refuses when invariant mode is not in effect (`Rune.ToUpperInvariant` of U+017F must be U+017F); with the variable check loosened, a write on the Mac's ICU fails that assertion and leaves the table unchanged. A comment in `SnapshotTests` says the fixture notifies its own overlay writes. Found while rerunning the writer: when the writer command has to rebuild `Grimoire.Server` in invariant mode, the regenerated OpenAPI document differs from the committed one and the build fails on OpenAPI drift; building first without the variable and running the command with `--no-build` works (for task 12.3's guide). The writer rewrote the table byte for byte; the class passes 14 of 14 with ICU and in invariant mode. `pnpm ios:test` passed 358 of 358; `pnpm validate` passed (`Grimoire.Server.Tests` 459 of 459) on its second run, after the first lost the validate database port to a container that had freed it by the rerun; `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775.
- **Changes, add path, Undo, and owned counts (group 7, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `AddTests`, `UpdateTests`, `DeleteTests`, `UndoTests`, and `OwnedCountTests` each failed first (no add path, `updateGroup`, `deleteGroup`, `undoAdd`, or `ownedCounts` to compile against), then passed. `UpdatedAtInvariantTests` came after the helper it guards: its hand-made sources show each forbidden form found outside `Timestamps.rewriteCopies` and the helper's own statement allowed, and a `copy.update(db)` added to `Edits.swift` fails its check of the real sources. `ConcurrencyTests` came after the code it races: with the update no longer re-reading its copy inside the transaction, an update after a delete leaves orphan copies and the test fails. With the index's commit observation removed, `OwnedCountTests` sees stale counts and fails. Choices the design leaves to the build: an add answers its group under its lowest added id, and an edit or `group(containing:)` under the addressed copy, as `collection-management` "Deterministic Representative Copy And Group Resizing" does (a snapshot keeps the lowest id); a change reads the effective prints it needs before its transaction (`EffectiveCatalog` reads asynchronously) and re-reads its copies inside it, and a copy there that names a print not yet read reruns the change, so an overlay written between the read and the transaction is not re-checked; a print id or finish equal to the stored one is no change, as in the web's changeset, so restating a print this catalog lacks keeps it; as on the web, an edit of a group whose print is in the catalog takes the print's name, set code, and number and checks the resulting finish, so a group whose stored finish its print no longer offers must change finish in that edit; a print change that gives no finish keeps `unknown`; an edit normalizes only the values it changes and keeps the rest as stored; `.sameAs` copies the stored fields as they are, so new copies join the source group, and is refused with `finishNotOffered` when the print no longer offers the copy's finish; `fieldTooLong` names the web's field (`name`, `set_code`, `collector_number`, `notes`); Undo counts a repeated id once and answers zeros for an empty list; the owned-count index rebuilds on the first read after a commit rather than at once, readers of one generation share one build, and every read rebuilds if the observation fails. Beyond the interfaces: public inits for `GroupChanges` and `CopyChanges`, with every field defaulted, and `AddCopiesRequest`'s fields readable. Owned-count performance (task 7.6; 25,000 copies over 5,000 prints, run inside `pnpm ios:test`): 26 ms for the first build and 22 ms for the rebuild after a commit, under the 2 s simulator gate (on macOS, `swift test` gives 17 ms); not yet measured on a device. `GrimoireCollectionTests`: 43 tests in 6 suites before the group, 63 in 7 after task 7.1, 80 in 8 after 7.2, 82 in 9 after 7.3, 86 in 10 after 7.4, 94 in 11 after 7.5, 100 in 13 after 7.6, and 102 in 14 after 7.7. `pnpm ios:test` passed all seven test bundles, 417 of 417 tests (358 before the group): `GrimoireTests` 39, `GrimoireUITests` 9, `GrimoireDataTests` 215, `GrimoireEventsTests` 50, `GrimoireCollectionTests` 102, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. Checks for the group 7 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.
- **Group 7 review fixes (12/15/2026).** The review closed with no material findings and accepted the build's choices; two minors were fixed. `UpdatedAtInvariantTests` now reads sources in subfolders too (a test with a nested folder pins it) and also finds `UPDATE OR …`, a quoted or `main.`-qualified `copies`, `REPLACE INTO` and `INSERT OR REPLACE INTO` `copies`, an upsert's `ON CONFLICT … DO UPDATE`, GRDB's `…AndFetch` record updates, and `onConflict: .replace`; its hand-made source holds each form, and the helper's one statement stays allowed. `ResolvedPrintsTests` pins the rerun of `withResolvedPrints`: a transaction asking for a print not looked up runs again and then answers its effective print, or nil for a print the catalog lacks; with `print(_:)` answering nil instead of throwing, both rerun tests fail. The catalog-close warnings from fixtures were left: `CatalogStore` has no close to call. `GrimoireCollectionTests` 106 tests in 15 suites; `pnpm ios:test` passed, 421 of 421; `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775.

- **Collection events (group 8, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `CollectionEventsTests` failed first (no `CatalogSearched` to compile against), then passed: each struct's name, `// payload:` comment, encoded keys, value kinds, and token cases equal the Event Table's row; samples cover every token case; at its largest values (each key's longest token, integers at `Int.min`) every payload is valid and under 512 bytes, and `copy_edited` holds exactly 8 keys. `CopyAdded.Source`'s `import` case is the Swift case `imported` with raw value `import`: `import` is a Swift keyword, so the case would need backticks, and `scripts/ios/event-contract.test.mjs` reads only unquoted case names, so it dropped the backticked token and failed. The wire token stays `import`. `add-ios-collection-portability`'s design names `Source.import`; it should use `.imported`. Each token property names its enum with its event (`CopyAdded.Source`), because several events nest a `Source` or `Scope` and the contract check finds a token's values through the property's declared type. `GrimoireEventsTests`: 50 tests in 6 suites before the group, 55 in 7 after. `node --test scripts/ios/event-contract.test.mjs` 34 of 34. `pnpm ios:test` passed all seven test bundles, 426 of 426 tests: `GrimoireTests` 39, `GrimoireUITests` 9, `GrimoireDataTests` 215, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 106, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. Checks for the group 8 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **App wiring, toasts, and Settings (group 9, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `AppModelTests` (its new `AppModelMembersTests` suite), `ToastCenterTests`, `ManaSymbolsTextTests`, `RefreshStatusTextTests`, and `ImageCacheSectionModelTests` each failed first (no members, `ToastCenter`, `ManaSymbolsText`, `CatalogRefreshSection`, or `ImageCacheSectionModel` to compile against), then passed. `AppModel` builds each member per store as Decision 19 says; the refresher and the image cache send the bare `CFBundleShortVersionString`. Only an activation that records `app_opened` (a cold start or a return from the background) calls `refresher.appBecameActive()`; `launch()` never calls it. Calls to the refresher run one after another, and the background Task takes its place among them as soon as the scene phase changes, so a background and an activation in one turn leave the refresher active; a test checks the outcome (the group 9 review fixes below replace it with one that fails without the chain). `refresh_done` comes from `completedRuns()`, subscribed before any refresher call. The image cache's in-memory decoded images live in `CardImageView.swift` as an `NSCache` with a 52,428,800-byte cost limit. Choices the coordinator accepted: one item takes the singular ("1 card updated.", "Refreshing 0 of 1 card."); the refresh and image cache sections have no header; during the back-off hour Refresh Now has no note, since the status line names the time; `removed_mb` and the size readout use mebibytes (`removed_mb` to the nearest one), the unit of the 300 MB cap. Signatures beyond Interfaces Produced: `CardImageView(url: URL?, placeholderName: String)` (a print may have no image link); `ToastCenter(sleep:)` with `current`, `show(_:key:action:)`, `dismiss()`, `dismiss(key:)`, and `performAction()`, where the newest toast always replaces the shown one and the key lets a screen dismiss only its own; `ManaSymbolsText(_:symbols:)` with `segments(_:symbols:)` and `spokenText(_:)`; `CatalogRefreshSection.display(_:now:timeZone:)`; `ImageCacheSectionModel(appModel:)`; and `AppModel.marketingVersion`. The two sections after Catalog push Settings' Clear Usage Log and About Grimoire rows below the fold, where the list does not build them, so `ShellTests.swift` gained a `scrolledTo(_:in:)` helper that swipes up until the row is on screen, used for those three taps; every assertion, "Events 3" included, is unchanged and passes. `GrimoireTests`: 39 tests before the group, 69 after. `pnpm ios:test` passed all seven test bundles, 456 of 456 tests: `GrimoireTests` 69, `GrimoireUITests` 9, `GrimoireDataTests` 215, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 106, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. Checks for the group 9 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **Group 9 review fixes (12/15/2026).** The review closed with no material findings and accepted the signature additions; four minors were fixed, each new test failing first. `CatalogRefresher.deinit` now finishes every status and run listener's stream, so `AppModel`'s `refresh_done` loop ends when the model and its refresher go away; `CatalogRefresherTests` drops a refresher and sees a `completedRuns()` loop and a `statusUpdates()` loop end. A model with a due collection print and a network that reads unavailable sends no request on `sceneBecameActive()`, and its refresher's status becomes `.waitingForNetwork`, so the refresher has the model's `networkStatus`. `ToastCenter.dismiss(key:)` now dismisses only a toast with an action; one without leaves on its 5-second timer. The "after {time}" strings read "after {date} at {time}" when the time is not today (clarified 12/15/2026 by the orchestrator: the next due time is usually tomorrow), in "Next refresh after …" and both back-off strings; App Strings says so, and `RefreshStatusTextTests` has a today and a not-today case for each. The ordering test was replaced: a network whose `isAvailable` waits at a gate, then active, background, and active in one turn, leaves exactly one call at the gate; with the calls to the refresher no longer chained, two reach it and the test fails (checked by removing the two awaits on the previous call). After the gate opens, the first run ends `interrupted` and the last activation starts a run. The earlier mutation check of the replaced test, which reported it passing without the chain, ran no test: `-only-testing` names a Swift Testing function only with its parentheses. `GrimoireTests` 73 tests; `GrimoireDataTests` 216. `pnpm ios:test` passed all seven test bundles, 461 of 461 tests; `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **Search tab and card detail (group 10, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `CatalogSearchModelTests`, `CardDetailModelTests`, and `AddOneModelTests` each failed first (no `CatalogSearchModel`, `CardDetailModel`, or `AddOneModel` to compile against), then passed; `SearchTests` failed first (no search field on the Search tab), then passed. The model tests share `GrimoireTests/Search/SearchModelFixture.swift`, a two-card catalog written with `CatalogStore.schemaSQL()` (its prices cover USD 1234.565, EUR only, and none), an AppModel over it, and an injected sleep the test ends by hand; the tasks name no file for it. The debounce's sleep and, for the stale-result case, the search itself are injected; an answer for earlier text is dropped by a generation count. A settled query equal to the one shown searches and records nothing. Text of one code point counts as none. `result_count` is the first page's rows. Card detail's representative print is the search row's, else (a recently viewed card) the one the catalog search gives for the card's exact name, else the newest print released on or before today (UTC), else the newest (changed by the group 10 review fixes below). Price lines are labelled by finish ("Nonfoil", "Foil", "Etched"); a EUR price uses `USDFormat` with `€`. Opening a card calls `refresh(printIDs:trigger: .view)` whenever a refresher exists; the refresher itself starts no run offline. The Add To Collection sheet uses the edit sheet's strings ("Finish", "Condition", "Notes", "Copies", "Save", "Cancel") and its toast key is `add-to-collection`; the artist shows as a label with a brush symbol and no words added. A refused or failed Add One or Add To Collection raises a toast without an action, "Couldn't add {name} ({SET} #{number}). Try again.", under the add's own key, and records no `copy_added` (clarified 12/15/2026 by the orchestrator; App Strings' "Add refused" row); `AddOneModelTests` and `CardDetailModelTests` each failed first on it, with a temporary trigger refusing the insert. `CardDetailModelTests`' online case now waits for the refresher's request, which its run sends after `refresh` returns. Task 10.5 needs the Search tab live, so this group made the Search half of task 11.5's `RootTabView` edit and placed the toast host above the tab bar (a bottom safe-area inset on every tab's content); Collection still shows its placeholder for group 11. Review screenshots (search, card detail, Add One's toast, and Add To Collection, in light, dark, and AX5) were attached to the review, not committed. `GrimoireTests` 73 tests before the group, 101 after; `GrimoireUITests` 9 before, 11 after. `pnpm ios:test` passed all seven test bundles, 491 of 491 tests: `GrimoireTests` 101, `GrimoireUITests` 11, `GrimoireDataTests` 216, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 106, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. Checks for the group 10 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **Group 10 review fixes (12/15/2026).** One material finding and four minors, each fixed with its test failing first where a test applies. Material: a change that settled on the query of a search still running (a trailing space, a retyped letter) bumped the generation, so that search's answer was dropped and nothing new ran, leaving the spinner or stale rows; `CatalogSearchModel` now tracks the running query apart from the shown one, leaves that search's task running, and bumps the generation only for any other change. `retypingTheTextOfASearchStillRunningKeepsItsAnswer` failed first (no rows after the answer); `returningToTheShownTextDropsAnAnswerForOtherText` guards the other side. Minors: the Add To Collection sheet has its own toast host, so a "Couldn't add" toast shows over the sheet that keeps the reader's input; both models take an injected owned-count lookup, and their tests hold it and see no count while the prints or rows already show; `SearchTests` checks "Owned: 1" and "Not Owned" inside the tapped print's own row (accessibility identifier `print {SET} #{number}`); App Strings' Search filters row names "Any Set". A recently viewed card's representative print now follows Decision 3's rule, read from the catalog search by the card's exact name; the fixture gained a newer special print (TSC #1, a memorabilia set) and `eachPrintRowNamesItsSetNumberAndRelease` failed first on it. Simulator checks with temporary logging, removed before the commit: after visiting Settings and Collection, one Add One toast was announced three times, once per visited tab's host, so `ToastCenter.show` now posts the one announcement (an injected `announce`, tested in `ToastCenterTests`) and `ToastHost` posts none; opening the full-screen `ImageViewer` did not fire card detail's `onDisappear`, and the Add One toast's Undo was still there after Done, so nothing changed there. `GrimoireTests` 104 tests. `pnpm ios:test` passed all seven test bundles, 494 of 494 tests: `GrimoireTests` 104, `GrimoireUITests` 11, `GrimoireDataTests` 216, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 106, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **Collection tab and Quick Add (group 11, 12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `CollectionModelTests` (12), `GroupDetailModelTests` (12), and `QuickAddModelTests` (11) each failed first (no `CollectionModel`, `GroupDetailModel`, or `QuickAddModel` to compile against), then passed; they run over a real `CollectionService` on an in-memory database with `SearchModelFixture`'s catalog, and hold an injected snapshot, search, or owned-count lookup where a case needs a load in flight. `CollectionTests` and `QuickAddTests` failed first with the Collection tab showing its placeholder, then passed. `ShellTests` had no Collection or Search placeholder checks to drop, and still finds "Events 3". Group 10's `Finish.label`, `Condition.label`, and `CopyAdded` init moved from `Search/CardDetailModel.swift` to `Components/CollectionLabels.swift`, with a nonisolated `CatalogPrint.title` (`{SET} #{number}`) the edit draft and Quick Add rows use. Edit and delete failures raise "Couldn't save the changes to {name}. Try again." and "Couldn't delete {name}. Try again." without an action, and an in-catalog group whose print no longer offers its stored finish shows "{SET} #{number} no longer has a {Finish} finish. Choose another finish." with no finish preselected (all three clarified 12/15/2026 by the orchestrator; App Strings' "Edit failed", "Delete failed", and "Finish no longer offered" rows); the edit sheet has its own toast host and stays open on a failure. Choices the design left open: each filter dimension (Finish, Condition, Price) takes one value or none; Unique Cards counts groups; a no-match under filters alone shows "No Matching Cards" with Clear Filters and no sentence; the collection view records nothing on its first load; Quick Add puts set-and-number matches first, then name matches, deduplicated by card and capped at 8, since a two-word name such as "giant growth" also fits the set-and-number pattern; Quick Add's refusal and failures show in its status line, never as a toast, and Full Form adds with source `quick_add`; the Quick Add sheet lists the field, actions, options, and log above its settings, so the options stay above the keyboard (found in the review screenshots); its close button is "Done"; Add One More is also hidden when the print no longer offers the group's finish or the catalog is unavailable; an Edit Copy that moves the copy out of the group keeps the detail on a copy still in it; a Save with no changes closes without a write; "Search Cards" selects the Search tab, which records `tab_selected`; Choose Printing lists the prints of up to 5 cards matching the stored name, and from the detail banner saves at once. "Owned counts on search rows are nil until the index loads" is tested on Quick Add's options, the Collection tab's only search rows. Review screenshots of the empty and filled collection, group detail, Edit Group, the delete confirmation, and Quick Add with its log, in light, dark, and AX5, were attached to the review, not committed. `GrimoireTests` 104 tests before the group, 139 after; `GrimoireUITests` 11 before, 14 after. `pnpm ios:test` passed all seven test bundles, 532 of 532 tests: `GrimoireTests` 139, `GrimoireUITests` 14, `GrimoireDataTests` 216, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 106, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **Group 11 review fixes (12/15/2026).** One material finding, five minors, and two test gaps, each fixed with its test failing first. Material: confirming the delete alert deleted nothing, because SwiftUI sets the alert's binding false, which cleared `pendingDelete`, before the Delete action's task ran `confirmDelete()`. It reproduced on the simulator before the fix: the new `CollectionTests.testConfirmADeleteCopyAndADeleteGroup` confirms a Delete Copy and a Delete Group and failed at "Delete Copy deleted nothing". The alert now uses `alert(_:isPresented:presenting:)` and passes the delete it showed to `confirmDelete(_:)`; `aDeleteConfirmedAfterTheAlertClosedStillDeletes` failed first, then passed, and the UI test now sees "Copies, 1" and then "No Cards Yet". Minors: Choose Printing from the banner keeps its sheet open, with its own toast host, until the save answers, and closes only when it saved (`onChoose` now answers whether it took the print). A group read that throws is no longer a missing copy: `GroupDetailModel` takes an injected group lookup, sets `errorDetails`, and the screen shows the collection's error with Try Again and Details (`aReadErrorIsNotAMissingGroup`). Each sort, filter, or settled search now records its collection_view_changed from its own query and answer, even when a later change's answer is shown (`aChangeAnsweredAfterANewerOneStillRecordsItsOwnEvent`, with a held snapshot read). `hasUnknownFinish` is set from each answer with no search or filter, and a narrower answer can only turn it on (`theUnknownFinishFilterFollowsTheCollection`). A failed Quick Add search is dropped, so Return asks again, and the status line shows "The card search failed. Press Return to try again.", the web's sentence with the phone's key in place of Enter (clarified 12/15/2026 by the orchestrator; App Strings' "Quick Add search failed" row; `aFailedSearchSaysSoAndReturnTriesItAgain`). Test gaps: a Save with no changes now returns from `GroupDetailModel.saveGroup` and `saveCopy` without a write or an event (`aSaveWithNoChangesWritesAndRecordsNothing` failed first on a changed `updated_at` and a `copy_edited`), and the edit sheet no longer checks; `aFailedSnapshotShowsTheErrorAndTryAgainLoads` calls the new `tryAgain()`, which Try Again calls, and sees the groups. `GrimoireTests` 145 tests; `GrimoireUITests` 15. `pnpm ios:test` passed all seven test bundles, 539 of 539 tests: `GrimoireTests` 145, `GrimoireUITests` 15, `GrimoireDataTests` 216, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 106, and `GrimoirePortabilityTests` and `GrimoireRecognitionTests` 1 each. `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set.

- **Documentation (group 12, 12/15/2026).** `main` had gained one claim commit since the branch was cut (`ShippedMigrationTests.swift` joins the shared write set), so it was merged first. `README.md` (the iPhone Status row, Data And Trademarks, Known Gaps), `docs/architecture.md` (the iPhone App section, with new Collection, Refreshed Prices, Catalog Refresh, Card Images, and Text Case bullets, and its packages table, `user.sqlite` row, and event list brought up to date; Repository Layout gained `src/contracts` and the text case table generator), `docs/development/ios.md` (No Network In Tests, the UI test switch's offline options, migrations `0010` to `0012`, The Shared Case Table, and Catalog Refresh And Card Images with every Settings status line from `CatalogRefreshSection`), `docs/design/design-system.md` (a Toasts bullet in iPhone Mapping), and `AGENTS.md` (the layout rule names `src/contracts/` in task 9.4's words of `add-collection-backup-format`, which had not added it). Each statement was checked against the code on the branch. The writer command was checked: with a server source touched so that `dotnet test` rebuilds `Grimoire.Server` with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true`, task 6.4's command fails with "OpenAPI drift: openapi/grimoire.json differs from the generated document"; `dotnet build tests/Grimoire.Server.Tests -c Release` and then the writer with `--no-build` rewrote the table byte for byte, and the class passes 14 of 14 without the variable. Mechanical corrections with no requirement or task effect: Decision 22, task 6.4, task 12.3, and the doc comment of `TextCaseContractTests.cs` give that two-step command (`dotnet format --verify-no-changes` on the file passes, and the class still passes 14 of 14); the Event Table's `copy_added` `condition` cell lists the six tokens as the spec's table does. Two findings the guides now state as the code does, for the orchestrator: group detail does not queue its prints for a `view` refresh, though Decision 8 says it does (card detail does, which is what the spec's "opens that card" asks); and the app that hosts `GrimoireTests` and `LaunchTests.swift`'s launch run without the UI test switch, so they open the simulator's own stores with the real transport and could refresh a collection someone added on that simulator. `pnpm run check:docs` passed; `pnpm check:naming` no hits; `pnpm check:openspec` 15 of 15; `pnpm test:scripts` 775 of 775; `pnpm check:write-set` inside the declared set. No Swift changed, so `pnpm ios:test` was not run.

- **Fix slice before acceptance (12/15/2026).** Xcode 27.2, iPhone 17 simulator on iOS 27.2. `main`'s claim commit adding `LaunchTests.swift` to the shared write set was merged first. Four fixes: (1) Group detail queues a `view` refresh, as Decision 8 says. `GroupDetailModel.open()` loads the group once, then, when its print state is `inCatalog`, calls `refresher.refresh(printIDs: [print id], trigger: .view)` as card detail does (only the group's one print, since a group is one print and its screen shows only that print's prices, where card detail queues every print of the card), and never for a no-print or not-in-catalog group; `GroupDetailView` calls `open()` in place of its first `load()`. `GroupDetailModelTests`' two new tests failed first (no `open()` or `refreshWork` to compile against), then passed: an online open, called twice, sends one `/cards/collection` request naming only the group's print, and a no-print and a not-in-catalog group queue nothing and send nothing. (2) No test launch can reach Scryfall. In a Debug build only, the app that hosts `GrimoireTests` (`XCTestConfigurationFilePath` in its environment) builds `AppModel` with `OfflineScryfallTransport` and `FixedNetworkStatus(available: false)` and its usual stores; `LaunchTests.swift` sets `GRIMOIRE_UI_TESTING=1` and keeps its assertion. A Release build has neither branch. No unit test can reach the hosting app's model; `LaunchTests` passed under the switch. `docs/development/ios.md`'s No Network In Tests states the closed behaviour, and its Catalog Refresh And Card Images and `docs/architecture.md`'s Catalog refresh bullet name the group's refresh. (3) `ShippedMigrationTests` pins `0010_catalog_print_overlay`, `0011_catalog_refresh_runs`, and `0012_recent_card_views` with the hashes its own `schemaHash` computes; with placeholder hashes the three cases failed first and printed them. (4) `CatalogRefresher.finish` lost its `left = run?.pending` hand-off: a `completed` outcome comes only when the run's queue is empty, and `finish` marks the run closing before any suspension, so later views already go to `lateViews`; the refresher tests pass unchanged. `pnpm ios:test` passed: `GrimoireTests` 147 tests in 17 suites, `GrimoireUITests` 15, `GrimoireDataTests` 216 in 22 suites, `GrimoireEventsTests` 55 in 7, `GrimoireCollectionTests` 106 in 15, and the portability and recognition packages 1 each. `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `pnpm run check:docs` passed; `pnpm check:write-set` inside the declared set; `grep -rn "URLSession.shared" src/ios` finds nothing.
- **Whole-change review fixes, round 1, part A (12/16/2026).** Part A of the whole-change review's fixes, in `GrimoireData` and `GrimoireCollection`; each new or changed test failed first, then passed. A1 (r2-1, material): the batch loop copied the run, awaited the network read, then built the batch from the copy but removed it from the live queue, so a view joining during that await was dropped unsent and as many collection prints were sent twice. The loop now takes each batch from the run as it is after the last await. `aViewWhileTheRunReadsTheNetworkJoinsTheNextBatchAndNothingIsSentTwice` (a network whose third `isAvailable` read waits; a view of 3 other prints joins while it waits) failed first: the viewed prints were never sent and 3 collection prints went twice. It now sees batches of 75, 75, and 3 with the viewed prints at the front of the second, no id twice, and `requested` equal to the ids sent. (The fix list's "75, 3, 75" contradicts its own "viewed at the front of the next batch"; the test follows the design's front-of-the-next-batch rule, as `aViewDuringARunJoinsItsNextBatchAtTheFront` does.) Audit of the other awaits: the loop's start reads the run after its awaits; `store` keeps only the run's counts across its write, which nothing else changes; `finish` copies the run after marking it closing, so later views go to the follow-up run and nothing else changes the copied fields. A2 (r2-2): `refresh(printIDs:trigger:)` and the collection run's start read the due prints, awaited the network, and started a run with that list; they now read the due prints again before starting, until no run has started while they were read (a counter of runs started). `aViewWhoseNetworkReadOutlastsARunSendsOnlyWhatIsStillDue` failed first (a `view` run started for 3 prints Refresh Now had just stored), and `aRefreshNowWhoseNetworkReadOutlastsAViewRunSendsOnlyWhatIsStillDue` failed first (batches 3, 75, 75 with 3 ids sent twice; now 3, 75, 72). A3 (r5-1 = r2-3, material): Refresh Now stayed disabled after cards were added, since `nextDue` was set only when a collection run started or a run finished. New `CatalogRefresher.lookAtCollection() async` sets `nextDue` from the collection again and publishes a changed status, sending nothing, and does nothing during a run or the back-off hour (Interfaces Produced); the app calls it from Settings (part B). With an empty stub, `lookingAtTheCollectionAfterAnAddMakesTheNewPrintDueAndSendsNothing` and `lookingAtANewCollectionTurnsNeverRefreshedIntoDueAndPublishesIt` failed; `lookingAtTheCollectionDuringARunOrTheBackOffHourChangesNothing` failed with the run and back-off guards removed (the back-off case showed a due time after the hour). A4 (r1-1 = r4-4 = r6-5): image links were kept from whatever host Scryfall named. `ScryfallCard` now keeps a `normal` link only when it is `https` on the host `cards.scryfall.io` (else nil, the card still parsing), and `CardImageCache.data(for:)` answers nil with no request for any other URL, so a bundled or stale link cannot reach another host either (Global Constraints, Scryfall and Image Cache, clarified 12/16/2026 by the orchestrator). `onlyHTTPSImageLinksOnCardsScryfallIOAreKept` (another host, plain `http`, a look-alike host, and text that is no URL) and `aURLThatIsNotHTTPSOnCardsScryfallIOIsNeverRequested` (four URLs; four requests and four files before the fix) failed first. The invented fixture links moved from `cards.example.test` to invented paths on `cards.scryfall.io`, with no other change to those tests. A5 (r2-5): URLSession added the device's `Accept-Language`; the transport's configuration now sets `Accept-Language: en` in `httpAdditionalHeaders`, which both the API and image requests go through (clarified 12/16/2026 by the orchestrator). `theURLSessionTransportAsksForEnglishOnEveryRequest` failed first (no additional headers). A6 (r1-2): browsing by a filter alone found the representative print of every matching card before `LIMIT` and `OFFSET`. `CatalogSearch` now chooses and orders the page's cards first by whether a print that is not special passes the print filters, then finds the representative only for the page's rows; with no text the qualifying cards come from one pass over the prints (`c.key IN (…)`), and with text each matched card is probed (`EXISTS`). Results and order are unchanged: `CatalogSearchTests` pass unchanged, and a one-off comparison (not committed) of the old and new statements over the bundled catalog gave identical rows for 13 searches (browse by rarity at offsets 0 and 500, by set, by colourless at offset 50, by type and two rarities, and eight text searches with and without filters, `of th` at offset 950 among them; 475 rows). `SearchPerformanceTests.browsingByRarityAloneIsUnderTheSimulatorGate` (Rarity = common, the first page and offset 500, 500 ms each) passed before the change, close to its gate, at 472 ms and 312 ms, and after it at 79 ms and 68 ms (iPhone 17 simulator, iOS 27.2, `-only-testing` runs of `SearchPerformanceTests` alone); in the final `pnpm ios:test`, beside the other suites, it took 228 ms and 79 ms, and the two-token search 53 ms and 135 ms. `sqlite3` on the Mac over the same catalog: 237 ms before, 56 ms after. Global Constraints, Performance records the measures. A7 (r6-4 = r3-3): `CatalogSearch` lower-cased the set filter with `lowercased()` and `Copy.normalized()` upper-cased the set code with `uppercased()`; they use `TextCase.lower` and `TextCase.upper` (the web's `Downcase` and `Upcase`). `theSetFilterLowerCasesByTheWebsTable` (U+A7CE, which the system lower-cases and the table does not) and `TextCaseTests.aCopysSetCodeUpperCasesByTheTable` (U+017F, which the system upper-cases to `S` and production's `Upcase` keeps) failed first. Left as they are: `CatalogStore.swift`'s two `lowercased()` calls on set codes (change 1's code, outside this change's write set; set codes there are looked up against the catalog's lower-case ASCII codes), `SearchFilterSheet`'s display-only rarity label, the `uuidString.lowercased()` calls on identifiers, and SQLite's `lower()` in the special-print rule, whose ASCII-only lower case finds `art series` exactly where the web's `Downcase` does (no other letter lower-cases to one of its ASCII letters without a combining mark). A8 (r3-1): the Name order was the web's identity key, while the spec asks for collection-management's list order, `CollectionSql`'s `ORDER BY lower(c.name), c.set_code, c.collector_number, c.finish, c.condition, c.notes NULLS LAST`. `.name` now compares the name lower-cased by `TextCase.lower`, then set code, collector number, finish token, condition token, and notes, each by UTF-8 bytes as stored with nil last, then the representative id; Recently Added's ties use it too. The identity key (`CompareIdentity`) now orders only Highest Value ties (clarified 12/16/2026 by the orchestrator; Decision 11 and task 6.5's wording updated). In `OrderingTests`, four pinned cases flipped and failed first: the two the fix list names (notes `B` before `a`; a nil set code last) and two that follow from the same rule (a nil collector number last; notes `Binder 2` before `binder 1`), plus a new Recently Added tie (notes `B` before `a`). A new case, `valueTiesLowerCaseNameAndNotesAndPutNilSetCodesFirst`, pins the identity key for value ties; it passed before and after. A9 (r3-2): collection search lower-cased with `Downcase`, where the web uses `ToLowerInvariant`; the needle and the fields now use `TextCase.lowerSimple` (clarified 12/16/2026 by the orchestrator; Decision 11 and task 6.6's wording updated). In `SnapshotTests`, `searchLowerCasesAsTheWebsDowncase` became `searchLowerCasesAsTheWebsToLowerInvariant`, with notes `İzmir trade`: `İz` and `İZM` find it, and `iz` finds nothing, under either mapping; `i̇z` (i and U+0307), which `Downcase` matched, failed first and now finds nothing, as on the web. Part A's final gate: `pnpm ios:test` passed all seven test bundles: `GrimoireTests` 148 in 17 suites, `GrimoireUITests` 15, `GrimoireDataTests` 227 in 22 suites (228 under `swift test` on macOS, with the exit test), `GrimoireEventsTests` 55 in 7, `GrimoireCollectionTests` 107 in 15 (snapshot 1.15 s by name, 0.81 s by value), and the portability and recognition packages 1 each. `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `git diff --check` clean; `grep -rn "URLSession.shared" src/ios` finds nothing; `pnpm check:write-set` inside the declared set.

- **Whole-change review fixes, round 1, part B (12/16/2026).** Part B of the whole-change review's fixes, in the app target, its tests, and the change's text; Xcode 27.2, iPhone 17 simulator on iOS 27.2. Each new or changed test failed first, then passed, unless the item says it is view-only. B1 (r5-1, material, app side): Settings' catalog refresh section now has a small model, `CatalogRefreshModel`, that has the refresher look at the collection (`lookAtCollection()`) before it follows the status, and again 100 ms after the last commit to the collection while the section is shown, so a print added since the last run turns Refresh Now on (Decision 8, clarified 12/16/2026 by the orchestrator). `CatalogRefreshModelTests` failed first: with a never-fetched print added before the section opened, or while it was shown, Refresh Now stayed off for the full 5 seconds. B2 (r4-1): an interrupted run's `refresh_done` reached the log after the background's flush. `CatalogRefresher` gains `stoppedRun()` (Interfaces Produced), the summary of the run the latest `appEnteredBackground()` stopped, once it has ended; `appEnteredBackground()` stays synchronous, since a transport that ignores cancellation would otherwise hold the app's background work. `sceneEnteredBackground()` awaits it and records `refresh_done` before it writes the log, and `AppModel` records each run once whether the run listener or the background sees it first (Decision 19, clarified 12/16/2026 by the orchestrator). `theRunABackgroundStoppedAnswersItsSummaryOnceItEnds` failed first (no such member), and `theBackgroundRecordsTheStoppedRunBeforeItWritesTheLogAndOnlyOnce`, against the old `sceneEnteredBackground()`, found no `refresh_done` in the log when it returned; without the once-only check it found two. The test cannot force the background to see the run before the listener does; that order is covered by the same check. B13 (r2-4, r4-3): `Fixture.appModel(...)` builds every `AppModel` in `AppModelTests.swift`, `SearchModelFixture`, `CatalogSearchModelTests`, and `ImageCacheSectionModelTests` with `StubTransport(.unexpected)`, which fails the test on any request, `FixedNetworkStatus(available: false)` unless the test passes another, and a scratch image folder. `noImageDirectoryMeansTheCachesFolder` still builds `AppModel` itself, as its subject is that default. `UsageLogSectionTests.swift` also builds `AppModel` with the defaults but is outside this change's write set and was left as is. B14 (r6-8): `openingAGroupOnlineRefreshesItsPrintOnce` reads the first run through `firstRun(_:)`, which fails the test after 5 seconds instead of hanging; no failing-first run, since it changes only how a test waits. B3 (r4-2): a group edit's `copy_edited` counted the merged group. It now counts the copies the edit changed, `copy_count` = the new copy count when the edit sets one, else the group's count before the edit, and `quantity_delta` = that minus the count before (clarified 12/16/2026 by the orchestrator). `aGroupEditThatMergesCountsTheCopiesItChanged` (a 2-copy Light Played group edited to Near Mint, matching a 3-copy group) failed first with `copy_count` 5 and `quantity_delta` 3. B4 (r5-2): group detail's `load()` and card detail's `collectionChanged()` raise a read generation when they start and drop an answer that comes back after a newer read started, and both screens read again 100 ms after the last commit, as the collection list does. `aReadThatAnswersLateDoesNotReplaceANewerOne` (group detail) and `aCountThatAnswersLateDoesNotReplaceANewerOne` (card detail) hold a first read that has already read, let a second read answer, then release the first; both failed first with the stale answer shown. `aBurstOfChangesReadsTheGroupOnce100MillisecondsAfterTheLast` and `aBurstOfChangesRereadsOnce100MillisecondsAfterTheLast` failed first with a read per commit. Both models gain a defaulted `sleep` parameter for the debounce. B11 (r6-2): group detail shows the print's `normal` image beside the group's name when its print is in this catalog, and a tap opens the enlarged viewer with `large`, as card detail does, so Decision 6 is now true of both screens. View-only; `CollectionTests` checks the image is there, and its two copy-row steps now scroll to the copies, which the image pushes down. A full-width image pushed Edit Group off the first screen, so the image is 96 points wide. B12 (r6-7): `CardImageView.fetch(_:images:network:)` holds the load decision. `CardImageViewTests` failed first (no such member) and now checks that offline with nothing cached answers "not downloaded" and sends no request, a cached image shows offline, and online with nothing cached downloads once. B15 (r3-4): the collection search drops leading White_Space before it cuts at 200 code points; `leadingSpaceDoesNotCountTowardThe200CodePoints` failed first. B5 (r5-3): a search by filters only with no match said `Nothing matches “”.`; it now says "No cards match these filters." (new App Strings row "Search no match, filters only"), and Clear Filters stays in the filter sheet. `aFilterOnlySearchWithNoMatchSaysTheFiltersMatchNothing` failed first. B6 (r5-4): Quick Add's field shows Return on its key (`.submitLabel(.return)`), matching "Press Return to try again."; view-only. B7 (r5-5): Quick Add's status line says the web's "No cards match “{q}”." when the current text's search answered with no options (new App Strings row "Quick Add no match"); a refusal or a failed search takes its place. `aSearchWithNoOptionsSaysNoCardsMatch` failed first. B8 (r5-6): `QuickAddModel.observeChanges()`, run by the sheet, reads the options' owned counts again after each commit, so a Full Form add shows at once. `ownedCountsFollowCommitsWhileTheSheetIsShown` failed first, against a loop that read nothing: the count stayed "Not Owned". B9 (r5-7): Quick Add's log Undo and Other Prints' Add One are `.controlSize(.large)`; the Other Prints Done and the toast's action put their 44-point frame inside the label with a rectangular content shape, so the whole square takes the tap; these are view-only. The group row's `×{n}` reads "{n} copies" or "1 copy" to VoiceOver (`CollectionModel.copiesLabel(_:)`, App Strings' Group row); `aRowsCopiesReadAsWords` came with it, and `CollectionTests` now finds the rows by "1 copy", "3 copies", and "2 copies", which the old label did not contain. B10 (r5-8): not confirmed. `SearchTests.testTheImageViewerKeepsTheUndoToast` adds one copy from card detail, opens the enlarged image, closes it, and finds Add One's Undo toast still there; it passed against the unchanged screen, so card detail's dismiss on disappear stays as it is, and the test stays. The card detail image gains the accessibility identifier "card image" for it. B16 (text): Plan Approval now points at Owner Approval, the Build Record no longer says it is empty, the proposal's shared edits name `LaunchTests.swift`, `ShippedMigrationTests.swift`, `Copy.swift`, and `CatalogStore.swift`, Decision 8 says group detail queues its one print, Decision 19's `ShellTests.swift` bullet names its `scrolledTo` helper, and Decision 6 holds after B11; Decision 11 already carried A8 and A9. `docs/architecture.md` and `docs/development/ios.md` now name the `Accept-Language: en` header, the `https` `cards.scryfall.io` rule for images, Refresh Now turning on after an add, and the tests' `Fixture.appModel(...)` default. B17: `CatalogStore.set(code:)` and `catalogPrints(setCode:collectorNumber:)` lower-cased set codes with the system's case data; both now use `CatalogStore.setCodeKey(_:)`, which is `TextCase.lower`. `theStoreLowerCasesSetCodesByTheWebsTable`, over a new print-less fixture set `qx` + U+A7CE, failed first: `set(code:)` found nothing for its upper-case code. The UUID lower-casing stays. B18: the spec delta's "Sort by value" scenario now orders ties by the web's name-and-identity key (`CollectionOrderingProductRule.CompareIdentity`) instead of the Name order; `openspec validate --strict` passes. B19: both guides say the collection search changes case as the web's `ToLowerInvariant` does, through the table's simple mapping, and the name orders and set codes as `TextCaseMapping` does. Validation: `pnpm check:naming`, `pnpm test:scripts` (775 pass), `pnpm ios:test` (every suite passed), `pnpm check:write-set`, `git diff --check`, no `URLSession.shared` under `src/ios`, `pnpm run check:docs`, `pnpm run check:openspec`, `pnpm exec openspec validate add-ios-catalog-and-collection --strict`, and `node --test scripts/ios/event-contract.test.mjs` pass.

- **Whole-change review fixes, round 1, confirmation (12/16/2026).** The six reviewers' confirmation pass over `cfe25a19..c3249a75` closed every finding from the first pass (reviewer 4's Decision 19 note only in part) and raised four minor ones, fixed here. Decision 19's `ShellTests.swift` bullet no longer says the edit drops placeholder checks, since the file on `main` had none. `QuickAddModel.loadOwnedCounts` drops an answer older than its newest read, as card detail's does: `aCountThatAnswersLateDoesNotReplaceANewerOne` (a search's count read that answers after a commit's reread) failed first with "Not Owned" in place of "Owned: 1", then passed. `URLSessionScryfallTransport` follows a redirect only to `https` on `api.scryfall.com` or `cards.scryfall.io` (Global Constraints, Scryfall); `theURLSessionTransportFollowsRedirectsOnlyToScryfallOverHTTPS` was written with the guard and does not compile without it. A full Highest Value tie, which the web leaves in its Name-ordered list's order since its sort is stable, now falls to the Name order in place of the representative id: `valueTiesOnTheWholeIdentityKeyKeepTheNameOrder` (notes "note" and "Note") failed first, then passed. `docs/architecture.md`'s Card images bullet names group detail, and its Catalog refresh bullet the redirect rule. Left as reviewers advised: `startCollectionRun` does not set `nextDue` after its reread (the run's finish sets it), and browsing by a narrow card-level filter alone takes 134 to 143 ms on a Mac for a first page where it took 12 to 35 ms, under the 500 ms gate. `pnpm ios:test` passed: `GrimoireTests` 165, `GrimoireUITests` 16, `GrimoireDataTests` 230, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 108, and the portability and recognition packages 1 each; `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; the event contract test 34 of 34; `pnpm run check:docs`, `pnpm run check:openspec`, and `openspec validate --strict` pass.

- **Acceptance (task 13.1, 12/16/2026).** `main` merged in (its claim commits only); at 27f154a1 on the build branch: `pnpm exec openspec validate add-ios-catalog-and-collection --strict` valid; `pnpm run check:openspec` 15 of 15; `pnpm run check:docs` passed; `pnpm check:naming` no hits; `pnpm test:scripts` 775 of 775; `node --test scripts/ios/event-contract.test.mjs` 34 of 34; `pnpm ios:catalog` up to date (120,276 prints, 39,412 Oracle cards); `pnpm ios:test` passed (`GrimoireTests` 165, `GrimoireUITests` 16, `GrimoireDataTests` 230, `GrimoireEventsTests` 55, `GrimoireCollectionTests` 108, and the portability and recognition packages 1 each); `pnpm stop --profile validate`, then `pnpm validate` passed (dotnet, frontend, and stack lanes, 7m26s); `pnpm check:write-set` 132 committed paths inside the declared set; `git diff --check main...HEAD` clean; `git diff main...HEAD --stat` touches only write-set paths; `grep -rn "URLSession.shared" src/ios` finds nothing. The owner's phone check (task 13.2) is recorded below when it is done.
- **Phone check (task 13.2, 12/16/2026).** Following the iOS guide's Only Builds From Main rule, the owner chose to merge first: the build branch was merged into `main` with `--no-ff` (98b318ab), and a Debug build of that `main` was installed on the owner's iPhone with `xcodebuild -allowProvisioningUpdates` and `xcrun devicectl device install app`. The owner passed every check: search finds a card offline; card detail loads its image online and shows it again offline; Add One and Undo work; Quick Add adds three cards in a row; the collection's value and copy tiles match the added cards; Settings shows a completed refresh. The check ran within about half an hour of the install, not after a day online: the owner accepted the completed refresh runs a card opened in that session, and the daily scheduled refresh of the collection has not yet been seen on the phone. The exported Usage Log holds three completed refresh runs, all opened by a card (`view`): the first asked for 14 prints in 1 request and took 380 ms, then 5 prints in 1 request (119 ms) and 4 prints in 1 request (306 ms), with nothing not found and no failed run. The owner asked for two follow-ups outside this change: mana symbols drawn as the real symbols instead of circled letters, and card images in the print list on card detail so a print is easier to pick.
- **Merge and archive (tasks 13.4 and 13.5, 12/16/2026).** Merged into `main` with `--no-ff` (98b318ab); archived with spec sync, adding 16 requirements to `openspec/specs/ios-application/spec.md`; on `main`, `pnpm exec openspec validate --all --strict` 21 of 21, `pnpm run check:openspec` 15 of 15, and `pnpm run check:docs` passed, and a confirmation pass over the archive found one material gap (the day-online wording above), now fixed. Nothing was uploaded and no branch was retired without the owner's answer. The device performance measures and the image cache size after a week of use were not recorded; they are deferred to the owner's later use of the phone.
