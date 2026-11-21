## ADDED Requirements

### Requirement: Deck Workspace Experience
The Vue application SHALL provide a lazily loaded `decks` feature at `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`, each with `requiresSession` route meta, reached from a "Decks" link in the application header. The feature MUST use only the app-owned API adapter and shared modules; card presentation it shares with the catalog or collection features, such as mana symbols and set badges, MUST come from `src/shared/cards/`.

- **List:** the owner's decks with name, format, and last update, an empty state, a "New deck" action, and deletion behind a confirmation dialog.
- **Forms:** name, format with Commander preselected, and notes, with field errors from the server; the new-deck form also offers optional create-time import text and renders an incomplete create-time preview in place without creating the deck.
- **Workspace:** the separate commander slot, the mainboard, sideboard, and maybeboard, and a canvas with `stacks`, `grid`, and `list` view modes and `role`, `type`, `mana_value`, `color_identity`, and `section` grouping, with lands after the other named role groups. The view mode and grouping MUST live in the URL query, defaulting to `stacks` and `role`. Each card offers keyboard-operable quantity, remove, and set-as-commander actions, and each commander a remove action. A Commander deck's workspace shows a "Playtest" `RouterLink` to the path string `/decks/{id}/playtest`, which the playtest feature owns; the link is a path, not an import of that feature, it renders only when that path resolves to a registered route other than the not-found route, and a non-Commander deck shows no link.
- **Catalog search:** a search that adds a chosen card to a chosen section with a quantity, through the catalog search operation, and renders the catalog-unavailable state when the catalog is not available.
- **Import:** a panel that previews pasted text or one uploaded file in a chosen mode and shows matched rows, issues, warnings, and the mutation summary while stating that nothing has been saved. Save Changes appears only for a complete preview. A stale apply MUST discard the preview, keep the current construction on screen, and tell the owner to import the deck list again. A pending preview MUST register unsaved work with the shared guard. Changing the mode, text, or file after a preview MUST discard the held preview; a mode change tells the owner to import the selected save mode again.
- **Report:** the ownership and value totals, mana curve, color distribution, and format legality, plus per-card legality badges and price anchors. When ownership is unknown, the report MUST say so instead of showing zero owned copies.
- **States:** every route MUST render loading, results, empty, not-found, deck-unavailable, and unexpected-error states, branching on Problem `type` rather than status alone. The app-owned Problem classifier MUST distinguish deck-unavailable with its state, deck import stale, deck conflict, deck import incomplete with its preview, deck item not found, and payload too large, so none of them renders as an unexpected error. A missing, foreign, or malformed deck identifier renders not-found in place.

#### Scenario: Create a deck with create-time import
- **WHEN** the owner submits the new-deck form with a name, a format, and complete import text
- **THEN** the deck is created with the imported construction and the browser opens its workspace

#### Scenario: Correct incomplete create-time import text
- **WHEN** the owner submits the new-deck form with import text that previews incomplete
- **THEN** the form shows the preview issues in place, keeps the entered values, and no deck appears in the list

#### Scenario: Preview and save an import
- **WHEN** the owner previews supported pasted text or an accepted file and selects Save Changes
- **THEN** the browser applies the client-held preview, announces the outcome, and renders the refreshed workspace

#### Scenario: Save a stale preview
- **WHEN** the construction changes after preview and the owner selects Save Changes
- **THEN** the browser discards the preview, keeps the current construction, and announces that the deck list must be imported again

#### Scenario: Share a workspace view
- **WHEN** the owner selects the grid view grouped by mana value and then refreshes or shares the URL
- **THEN** the workspace reopens in the grid view grouped by mana value

#### Scenario: Operate the workspace with a keyboard
- **WHEN** a user traverses the canvas, a card's action menu, the search, the import panel, and the delete confirmation using only the keyboard
- **THEN** every action is reachable, focus stays visible with no trap, a menu or dialog closed by Cancel or Escape returns focus to its opener, and after a confirmed deletion or removal focus moves to the next row or card, else the previous one, else the list or section heading, and the outcome is announced

#### Scenario: Follow the Playtest link
- **WHEN** the owner opens a Commander deck's workspace and activates the "Playtest" link
- **THEN** the router navigates to `/decks/{id}/playtest` by path, and the `decks` feature imports nothing from the playtest feature

#### Scenario: Show unknown ownership
- **WHEN** the workspace report arrives with unknown ownership
- **THEN** the report states that ownership is unknown and still shows value, curve, color, and legality

## MODIFIED Requirements

### Requirement: Bounded Frontend Payload And Browser Storage
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, the lazy `admin` route group at or below 60 KiB gzip, the lazy `collection` route group at or below 60 KiB gzip, and the lazy `decks` route group at or below 120 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`; system mode removes it.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, admin, collection, and decks JavaScript remain within their gzip budgets, and every emitted deck chunk belongs to a budgeted group

#### Scenario: Inspect browser storage
- **WHEN** any release browser test completes
- **THEN** browser storage holds at most the `grimoire:theme` entry with a permitted value, and storage and the current URL contain no identity secret or token material
