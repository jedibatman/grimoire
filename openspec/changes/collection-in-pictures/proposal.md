## Why

The collection page is a list of text rows. It shows no card pictures, splits one printing into several rows by finish, puts five large add tiles and an analytics panel above the first card, and offers search but no filters. The owner's 11,718 copies make 5,552 rows, all drawn at once.

This is piece 2 of the web collection work the owner chose on 12/24/2026. They picked a grid of pictures, one entry per printing with an easy switch to one per card, and no single click that deletes.

**Status: approved by the owner 12/24/2026; building.**

## What Changes

- **Pictures.** The page opens as a grid of card pictures, three across on a phone and six on a desktop, with a list view one press away.
- **One entry per printing, or per card.** A Printings and Cards switch. Foil and nonfoil copies of one printing share an entry. The browser remembers the choice, and Grid or List with it.
- **Clear money.** A value that covers several copies says "total". The three statistics tiles become one line.
- **Filters.** Color, type, set, rarity, and finish, kept in the address like the catalog's.
- **Loads in parts.** 120 entries at first, and more as the owner scrolls.
- **One Add button.** It opens a short menu with today's five ways to add. The analytics panel goes; Analytics stays in the main links.
- **Edit by pencil, delete only on the card page.** The card page gains the picture and Other Copies: every other copy of the same card, each with its price and its own pencil. **Removed from the list: the Delete button.**

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `collection-management`: gains "Collection List Entries", "Collection List Filters", and "Collection Card With Its Other Copies"; "Collection Aggregates And Ordering", "Collection Search", and "Authenticated Collection Maintenance Journeys" change to match.
- `modern-dotnet-platform`: "Collection Feature And Collection Table" lets the browser list answer entries while the public list answers groups.
- `vue-frontend-application`: gains "Collection In Pictures", "Collection List Filter Controls", "Collection Add Menu", and "Collection Card Page"; the requirements on the collection's experience, search, return, wording, and events, browser storage, Quick Add's link, outcome notices, and Home change to match.

## Impact

- **Backend:** the browser list route answers entries instead of groups and takes a view and filters; the browser item route adds the picture and the other groups. One new Catalog contract. No write, table, or index changes.
- **Frontend:** the collection list and card page, Home's shared read, and one new remembered preference in Local Storage.
- **Generated contracts:** `grimoire.json` and `schema.ts` change; `grimoire-public.json` must not. The two browser routes serve only this website, which ships with them.
- **Documents:** `README.md`, `docs/architecture.md`, `docs/design/design-system.md`, and `docs/development/development.md`.
- **Coordination:** `deck-builder-loop` holds a `building` claim and is paused. It owns no file this change owns; both share test files, the generated contracts, the README, and two guides (design, Decision 10).
- **Not in scope:** the count editor and Undo on removal, the rest of the Your Copies page, new ways to add cards, how values are worked out, saved filters, choosing several cards at once, and the iPhone app. Each belongs to a later piece or to none.
