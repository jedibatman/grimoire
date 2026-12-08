## Why

Building a deck feels like filling in a form, not like a loop. The search sits below the whole deck list, and its Add button sets a quantity instead of adding one (`src/frontend/src/features/decks/DeckSearchPanel.vue`, `PUT /app-api/decks/{id}/entries`). Each add scrolls the result out of sight. The new-deck form asks for four fields before you can add a card.

There is no way to add a card to a deck from where you find it. The catalog and the collection have no Add To Deck control.

You can't see whether the deck is legal while you build it. Each card shows its own legality, but the deck as a whole has no check. The Commander validation report exists, but only the playtester reads it (`IDeckCommanderValidation`, "No transport exposes the report"). No 60-card format has deck checks at all.

Undo can overwrite newer edits. It sends the old quantity back with no version check, so an Undo pressed after another tab changed the deck undoes that tab's work too.

This is change 4 of the product roadmap, "Deck Builder Loop". The owner made seven decisions for it on 12/8/2026 (design, Owner Decisions). Export and goldfishing belong to change 5.

**Status: drafted 12/8/2026; plan review closed 12/8/2026 after six rounds; owner approved 12/8/2026. Builds after "Collection Lookup And Quick Add" merges.**

## What Changes

- **Search beside the deck.** Wider than 60rem, the workspace puts Add Cards on the left and the deck on the right, under a Deck Check bar. On a phone they stack, Add Cards first. Import, Ownership And Value, and Mana Curve And Colors move below as closed sections.
- **One press adds one copy.** Search runs as you type. Each result has a "+" that adds one copy to the chosen section (Main, Side, Maybe) and keeps focus, so three presses add three copies. Every card in the deck gets "−" and "+" steppers. A new atomic operation does the add: `POST /app-api/decks/{id}/entries`.
- **A Deck Check bar.** The workspace now carries a deck check.
  - **Commander:** the existing Commander validation report.
  - **The ten 60-card formats:** new constructed checks. At least 60 main, at most 15 sideboard, at most 4 copies by name (basic lands and any-number cards exempt, seven-copy cards up to seven), and restricted cards (Vintage, and Timeless in the catalog data) at most 1. Banned and not-legal cards count as problems.
  - **Brawl and Oathbreaker:** card legality only.
  - **Explorer:** size and copy checks only, because the catalog data has no Explorer legalities.
  - The bar shows "Legal In Modern" or "Not Legal Yet · 3 Problems", with the problems one press away.
- **Add To Deck from the catalog and the collection.** Catalog search results, catalog print rows, and collection card detail get an Add To Deck control through the slots that change 3 adds. The first press asks which deck, or makes a new one. Later presses add one copy to the remembered deck until you change it.
- **Undo can't overwrite newer edits.** Manual construction changes accept `If-Match` with the deck fingerprint. A mismatch answers `412` `deck-changed` and writes nothing. Undo always sends it. Undo now also covers adds.
- **A quicker new deck.** New Deck asks only for a name and a format, then opens the workspace with the search focused. Notes move to Edit Deck, and the pasted list sits behind "Paste A Deck List Instead".

Nothing is added to the public `/api/v1` API, and the schema does not change.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `deck-management-and-import`:
  - Adds four requirements: the add-copies operation, the version precondition, the deck check, and the constructed deck check.
  - Changes three: "Deck Construction Serialization", "Deck Browser Transport", and "Commander Validation Contract" (the report now reaches the browser as the deck check).
- `vue-frontend-application`:
  - Adds the builder layout, the Deck Check bar, the Add Cards panel, the inline steppers, and Add To Deck.
  - Changes "Deck Workspace Experience" and "Deck Card Undo".
- `delivery-and-operability`: "Deck Diagnostics" gains the refused-precondition event `1826`.

## Impact

- **Backend:**
  - `src/backend/Grimoire.Server/Features/Decks/**` gets the add operation, the precondition, the deck check, and the constructed validator.
  - `Infrastructure/Diagnostics/DiagnosticEvents.Decks.cs` gets event `1826`.
  - The committed OpenAPI documents and the generated `schema.ts` change.
- **Frontend:**
  - `src/frontend/src/features/decks/**` gets the workspace layout, the Deck Check bar, Add Cards, the steppers, the Add To Deck providers and dialog, the quick new deck, and Undo.
  - `src/frontend/src/api/decks.ts` and `src/frontend/src/api/problem.ts` change.
- **Tests:**
  - Integration tests under `tests/Grimoire.Server.IntegrationTests/Decks/**`, plus the diagnostics registry and the OpenAPI expectations.
  - Unit tests in the decks feature.
  - The deck journeys and accessibility e2e files.
- **Docs:** the design guide's Undo rules (`docs/design/design-system.md`), `docs/architecture.md`, `docs/operations/operations.md`, and the Decks row of `README.md`.
- **Order:** this change plans now and builds after "Collection Lookup And Quick Add" merges, because it fills the slots that change adds (design, Decision 1).
