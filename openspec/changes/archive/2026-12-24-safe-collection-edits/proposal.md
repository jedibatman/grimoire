## Why

Correcting one card on the collection page can quietly delete others. The edit form changes every copy in a row at once and does not say so. On a disposable copy of the app, a row of three Lightning Bolts was opened, Quantity set to 1 and Condition to Damaged, as someone might to say "one of these is damaged". Two copies were deleted with no question, and the message was "Card updated successfully." Changing a condition so that one row matches another also merges them without a word.

Three smaller problems on the same pages make it worse. Saving or cancelling an edit drops the search and returns to the top of a 5,552-row list. "Unique Cards" counts rows, so it says 5,552 when the owner has 3,958 different cards. And the pages speak the app's language ("group", "internal ownership", "Oracle-card matches") instead of a collector's.

This is piece 1 of the web collection work the owner chose on 12/24/2026 after a product review. The full count editor and the picture grid are later pieces, so this one stays small.

**Status: approved by the owner, built, reviewed, and merged into local `main` 12/24/2026; archived. Not uploaded to GitHub.**

## What Changes

- **Ask before copies are removed.** The edit form says "Changes here apply to all 3 copies." Saving a lower quantity first asks "Remove 2 of 3 copies of Lightning Bolt?" and sends nothing until the owner confirms. The notice after a save says how many copies were removed, or that they were combined with copies the owner already had.
- **Return to your place.** Saving or cancelling an edit, and Back To Collection on the card page, open the same search and sort, with focus on the card you left.
- **Count different cards.** The browser collection list's statistics gain `different_cards`. The collection page and Home show it in place of "Unique Cards". `unique_cards` stays as it is: the number of rows.
- **Plain words.** Rows are called entries. Text about how the app is built is rewritten, the "Premium" labels on Analytics go, the two internal ID codes leave the card page, the "Catalog" tag leaves every row, and large numbers get commas.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `collection-management`: "Collection Aggregates And Ordering" adds the count of different cards; "Collection Search" says the answer's shape is the same with and without a search, now that the shape grows.
- `vue-frontend-application`: gains "Collection Edit Confirmation", "Return To The Collection List", and "Plain Collection Wording"; "Collection List Search", "Signed-In Home", "Analytics Dashboard Experience", and "Analytics Entry And Product Instrumentation Experience" change their wording.

## Impact

- **Backend:** one new product rule and one new member in the browser list's statistics. No route, write, or database change.
- **Frontend:** the collection pages, Home's totals, the catalog list's result count and add panel, and the analytics pages' text.
- **Generated contracts:** `grimoire.json` and `schema.ts` change; `grimoire-public.json` must not. `/api/v1/cards` has no statistics today and gains none.
- **Documents:** `docs/architecture.md` and `docs/design/design-system.md`.
- **Coordination:** `deck-builder-loop` holds a `building` claim but has been paused since 12/9/2026. This change builds now beside it; the ten files both declare are shared, and its branch has changed only the two generated contracts among them (design, Decision 7).
- **Not in scope:** editing one copy of several, Undo for an edit or a delete, moving Delete off the list, pictures, one entry per printing, icons, the add tiles, what analytics counts as a gain, and the iPhone app. Each belongs to a later piece.
