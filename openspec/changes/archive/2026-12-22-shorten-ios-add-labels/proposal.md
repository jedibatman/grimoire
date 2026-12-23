## Why

The Repository Owner checked the iPhone app on 12/17/2026 and sent feedback on its add buttons. "Add One" on every print row and "Quick Add" in the Collection toolbar read long on a phone. On the Collection screen, the icon-only Filters button and the Quick Add button sit next to each other at the top right, and iOS 27's Liquid Glass draws adjacent bar buttons in one shared capsule, so in the owner's words "the collection view having both the filter and the quick add together looks like a single button and needs to be separated visually (like a button group perhaps)."

The owner's decisions page (12/17/2026) split the phone feedback into four changes. This one is the add buttons: "Add" on rows, a "+" icon in the Collection toolbar that VoiceOver reads as "Add", and an Add Cards title for the Quick Add screen. "Add To Collection" and "Add One More" stay as they are, and the web keeps "Add One" and "Quick Add".

**Status: approved by the owner 12/17/2026 (plans page version 4); built, reviewed, and merged into `main` 12/22/2026; archived; checked by the owner on their phone 12/23/2026.**

## What Changes

- **Print rows.** Each print row on card detail shows "Add" instead of "Add One". VoiceOver reads "Add {SET} #{number}".
- **The Add Cards screen.** The screen the Collection toolbar opens, which the app calls Quick Add today, is titled "Add Cards". Its main action and each Other Prints row show "Add" instead of "Add One", and the rows read "Add {SET} #{number}".
- **Collection toolbar.** The "Quick Add" text button becomes a plus icon (`plus`) that VoiceOver reads as "Add". A fixed toolbar spacer between Filters and Add makes iOS draw them as two separate glass buttons rather than one merged capsule.
- **Unchanged.** Toasts and notices, usage events and their tokens, the toast key `add-one`, stored settings keys, type and file names, "Add To Collection", "Add One More", "Other Prints", "Full Form", and the web app.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: "Phone Owned Counts And Add One", "Phone Quick Add", "Phone Exact Add Undo", "Collection And Search Tabs", "Collection Usage Events", and "Print Images In Print Lists" use the new labels; "Collection And Search Tabs" also requires Filters and Add to be drawn apart. Requirement headings stay as they are (design, Decision 3).

## Impact

- **App:** `Collection/CollectionView.swift` (toolbar), `Collection/QuickAddModel.swift` and `Collection/QuickAddSheet.swift` (title and buttons), and `Search/CardDetailView.swift` (one button and its accessible name).
- **Tests:** the UI tests that find buttons by "Add One " or "Quick Add" (`QuickAddTests`, `CollectionTests`, `SearchTests`, `SymbolsAndPrintsTests`), and a new `CollectionToolbarTests`.
- **Docs:** `README.md`, `docs/architecture.md`, and `docs/development/ios.md`, where they describe the phone's Quick Add.
- **Unchanged:** the user database (no migration), the usage event contract, the bundled catalog, the web app and `vue-frontend-application`, and the `grimoire-app` project.
- **Dependencies:** none.
