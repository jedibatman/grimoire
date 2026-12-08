## ADDED Requirements

### Requirement: Deck Builder Layout
The deck workspace SHALL put a Deck Check bar ("Deck Check Bar") at the top, under the deck heading, and then an Add Cards panel and the deck canvas column, which holds the commander slot above the canvas heading and the canvas. Wider than `--breakpoint-wide` (60rem), Add Cards and the canvas SHALL sit side by side, Add Cards first, so an added card shows beside the search; Add Cards SHALL stay in view while the deck scrolls, its height bounded by the viewport and its results scrolling inside it, so a focused result is never hidden. At or below it they SHALL stack in one column, Add Cards first, with a "Jump To Cards" link under the search that moves focus to the canvas heading. The import panel, the ownership and value report, and the mana curve and colors tables SHALL follow as closed disclosure sections named "Import A Deck List", "Ownership And Value", and "Mana Curve And Colors", each opened with one keyboard action. The workspace keeps one filled control.

#### Scenario: Build at desktop width
- **WHEN** the owner opens a deck workspace at 1440 pixels
- **THEN** the Deck Check bar is above Add Cards and the canvas, which are side by side, and the three disclosure sections below them are closed

#### Scenario: Build on a phone
- **WHEN** the owner opens a deck workspace at 390 pixels
- **THEN** the Deck Check bar, Add Cards, and the canvas are in one column in that order, and "Jump To Cards" moves focus to the canvas heading

### Requirement: Deck Check Bar
The Deck Check bar SHALL show the workspace's deck check ("Deck Check" in `deck-management-and-import`) as a headline and up to four facts, and SHALL offer a "Show The Problems" disclosure that lists every error and then every warning by its sentence. The bar's warning count and its warning list SHALL leave out the `unsupported_card_capabilities` warning, an engine-coverage note for the playtester; the workspace's deck check still carries it. The headline SHALL read "Legal In {Format}" for a legal check with no warnings, "Legal, With {n} Warning(s)" for a legal check with warnings, "Not Legal Yet · {n} Problem(s)" for a not-legal check, and "Card Legality Only" for a legality-only check, with the count of cards banned or not legal as its first fact. When card legality was not checked (Explorer) and there is no error, the headline SHALL read "Size And Copies OK · Card Legality Not Checked", never "Legal In Explorer", and the bar SHALL say that Explorer card legality is not in the catalog data. The facts SHALL show the card count against the format's target ("97 / 100 cards" for Commander, "58 main (min 60)" and "15 / 15 sideboard" for constructed), the commander count for Commander, and the first errors by sentence. A legality-only bar SHALL say which rules it does not check. When the workspace has no deck check, the bar SHALL say the check is unavailable while the card catalog cannot be read. The bar SHALL update from each mutation's workspace without a separate request, and its headline SHALL be announced politely when the status changes; a legality-only bar SHALL announce its headline with that count when the count changes. The status SHALL be conveyed in text, never by color alone. At or below `--breakpoint-narrow` the bar SHALL fold to its headline, its card count (for a legality-only check, its count of cards banned or not legal), and a control that reads "Show" and is named "Show The Problems".

#### Scenario: See a Commander deck short of 100 cards
- **WHEN** the owner opens a Commander deck with 97 playable cards and two cards outside its color identity
- **THEN** the bar reads "Not Legal Yet · 3 Problems", shows "97 / 100 cards", and "Show The Problems" lists the size and both color identity sentences

#### Scenario: Watch the bar turn legal
- **WHEN** the owner adds the sixtieth mainboard card to an otherwise legal Modern deck
- **THEN** the bar reads "Legal In Modern" without a page reload, and the change is announced once

#### Scenario: A legal Commander deck with capability warnings only
- **WHEN** a legal Commander deck's only warnings are `unsupported_card_capabilities`
- **THEN** the bar reads "Legal In Commander" and lists no warning

#### Scenario: See an Oathbreaker deck
- **WHEN** the owner opens an Oathbreaker deck
- **THEN** the bar reads "Card Legality Only", says deck size and signature spell rules are not checked, and shows the count of cards not legal

### Requirement: Add Cards Panel
The Add Cards panel SHALL search the catalog as the owner types, through the catalog search operation, after 2 or more characters and 250 milliseconds without typing, showing at most 20 results and discarding any answer older than the latest query. A section control (Main, Side, Maybe) SHALL choose where adds go and SHALL default to Main. Each result SHALL show the card's name, type line, mana cost, and how many copies the deck holds across its sections ("In deck: {n}") from the current workspace; it SHALL show "Owned: {n}" from the collection's owned counts when they can be read and nothing when they cannot. Each result SHALL have a "+" button, named "Add one {card name} to {Section}" where `{Section}` is Mainboard, Sideboard, or Maybeboard, that adds one copy through the add-copies operation with no print preference, and a "More actions" menu holding Set As Commander (Commander decks only) and Add To each other section. Focus SHALL stay on the pressed control after an add, so repeated presses add repeated copies. Every construction request the workspace sends for one deck (Add Cards adds, steppers, card menu actions, commander designation and removal, import apply, and Undo) SHALL run one at a time in press order, each computed from the latest stored workspace when it starts, so an older answer never replaces a newer one on screen and no press is lost; a button whose request is queued or running keeps its label. The panel SHALL render the catalog-unavailable state when the catalog is not available.

#### Scenario: Add three copies by pressing + three times
- **WHEN** the owner types "bolt", waits for results, and presses the Lightning Bolt "+" three times
- **THEN** the deck holds three more Lightning Bolt in the mainboard, the result reads "In deck: 3", and focus is still on that "+"

#### Scenario: Type faster than the search
- **WHEN** the owner types "coun" and then "bolt" before the first answer arrives
- **THEN** only the results for "bolt" are shown

#### Scenario: Two presses run in order
- **WHEN** the owner presses "+" on two different results and the server is slow to answer the first
- **THEN** the second request starts only after the first answers, both cards are added, and the canvas, "In deck", and the Deck Check bar show both

#### Scenario: Add to the sideboard
- **WHEN** the owner chooses Side and presses a result's "+"
- **THEN** one copy is added to the sideboard and the mainboard is unchanged

### Requirement: Inline Copy Steppers
Each card in the canvas, in every view mode, SHALL show its copy count between a "−" button and a "+" button, named "Remove one {card name}" and "Add one {card name}". "+" SHALL add one copy to that entry and "−" SHALL remove one, and "−" at one copy SHALL remove the entry. Each SHALL raise the same notice with Undo as the card menu's copies change and removal, and SHALL run through the per-deck request order of "Add Cards Panel". The card menu SHALL keep its other actions, including Add one copy and Remove one copy, which run through the same request order.

#### Scenario: Step a card down to zero
- **WHEN** the owner presses "−" on a card with one copy
- **THEN** the entry is removed, a removal notice with Undo shows, and focus moves as after a removal

### Requirement: Add To Deck From Catalog And Collection
The decks feature SHALL fill the shared extension slots `catalogResultExtrasSlotKey`, `catalogPrintExtrasSlotKey`, and `collectionCardActionsSlotKey` ("Shared Extension Slots") through its manifest, with order 20, with an "Add To Deck" control for a signed-in user, and SHALL render nothing for a signed-out visitor or for a collection card without an Oracle card. The control SHALL add one copy to the mainboard of the chosen deck through the add-copies operation: with no print preference from a catalog result, and with that exact print from a catalog print row, the featured print, or a collection card with a print.

With nothing remembered the control SHALL be named "Add To Deck: {card name}". The first use SHALL open a dialog named "Add To Which Deck?" that lists the owner's decks in the deck list's order, with name and format, and a "New Deck" choice that asks for a name and a format and creates the deck before adding. A "Keep adding to this deck" checkbox, checked by default, SHALL make the chosen deck the remembered deck. While a deck is remembered, the control SHALL read "Add To {deck name}", be named "Add To {deck name}: {card name}", and add without a dialog, with a "Change Deck" control beside it, named "Change Deck: {card name}", that opens the dialog. The remembered deck SHALL be held in memory for the browser tab, never in browser storage ("Bounded Frontend Payload And Browser Storage"), and SHALL be forgotten when that deck answers not found, when the signed-in user changes or signs out, and when the page reloads. Each add SHALL raise a notice naming the card, the deck, and the section ("Added Swords to Plowshares to Atraxa Superfriends (Mainboard).") with Undo ("Deck Card Undo"), its one action. The provider for a signed-out visitor SHALL render nothing and load neither the dialog nor the deck API. Add To Deck adds and their Undo do not use the workspace's request order; after each answer they invalidate the deck's workspace and list queries instead of writing them. The catalog and collection features MUST NOT import the decks feature.

#### Scenario: Add from catalog search for the first time
- **WHEN** a signed-in owner with two decks presses Add To Deck on a catalog search result, picks a deck, keeps "Keep adding to this deck" checked, and confirms
- **THEN** one copy with no print preference is in that deck's mainboard, the notice names the deck, and every Add To Deck control now reads "Add To {deck name}"

#### Scenario: Add the exact print from a catalog detail page
- **WHEN** an owner with a remembered deck presses Add To {deck name} on a print row
- **THEN** one copy with that exact print is added with no dialog

#### Scenario: The remembered deck was deleted
- **WHEN** the remembered deck was deleted and the owner presses Add To {deck name}
- **THEN** nothing is added, the remembered deck is forgotten, and the dialog opens with a notice that the deck no longer exists

#### Scenario: Create a deck from the dialog
- **WHEN** the owner chooses New Deck in the dialog, enters "Mono-White Pauper" and Pauper, and confirms
- **THEN** the deck is created, one copy is in its mainboard, and it becomes the remembered deck

#### Scenario: Reload after choosing a deck
- **WHEN** an owner with a remembered deck reloads a catalog page and presses Add To Deck
- **THEN** the dialog opens, and browser storage holds no deck entry

#### Scenario: Open the catalog before any Add To Deck
- **WHEN** a signed-in owner with nothing remembered opens a catalog search page
- **THEN** Add To Deck controls render and no `/app-api/decks` request is sent until the first press

## MODIFIED Requirements

### Requirement: Deck Workspace Experience
The Vue application SHALL provide a lazily loaded `decks` feature at `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`, each with `requiresSession` route meta, reached from a "Decks" link in the application header. The feature MUST use only the app-owned API adapter and shared modules; card presentation it shares with the catalog or collection features, such as mana symbols and set badges, MUST come from `src/shared/cards/`.

- **List:** the owner's decks with name, format, and last update, an empty state, a "New deck" action, and deletion behind a confirmation dialog.
- **New deck:** a name and a format with Commander preselected, with field errors from the server, and a "Paste A Deck List Instead" disclosure that offers optional create-time import text and renders an incomplete create-time preview in place without creating the deck. A created deck SHALL open its workspace with focus in the Add Cards search.
- **Edit deck:** name, format, and notes, with field errors from the server.
- **Workspace:** the layout of "Deck Builder Layout"; the Deck Check bar; the Add Cards panel; the separate commander slot, the mainboard, sideboard, and maybeboard, and a canvas with `stacks`, `grid`, and `list` view modes and `role`, `type`, `mana_value`, `color_identity`, and `section` grouping, with lands after the other named role groups. The view mode and grouping MUST live in the URL query, defaulting to `stacks` and `role`. Each card offers keyboard-operable copy steppers ("Inline Copy Steppers"), and remove and set-as-commander actions, and each commander a remove action. A Commander deck's workspace shows a "Playtest" `RouterLink` to the path string `/decks/{id}/playtest`, which the playtest feature owns; the link is a path, not an import of that feature, it renders only when that path resolves to a registered route other than the not-found route, and a non-Commander deck shows no link.
- **Import:** a panel that previews pasted text or one uploaded file in a chosen mode and shows matched rows, issues, warnings, and the mutation summary while stating that nothing has been saved. Save Changes appears only for a complete preview. A stale apply MUST discard the preview, keep the current construction on screen, and tell the owner to import the deck list again. A pending preview MUST register unsaved work with the shared guard. Changing the mode, text, or file after a preview MUST discard the held preview; a mode change tells the owner to import the selected save mode again.
- **Report:** the ownership and value totals, mana curve, color distribution, and format legality, plus per-card legality badges and price anchors. When ownership is unknown, the report MUST say so instead of showing zero owned copies.
- **States:** every route MUST render loading, results, empty, not-found, deck-unavailable, and unexpected-error states, branching on Problem `type` rather than status alone. The app-owned Problem classifier MUST distinguish deck-unavailable with its state, deck import stale, deck conflict, deck changed, deck import incomplete with its preview, deck item not found, and payload too large, so none of them renders as an unexpected error. A missing, foreign, or malformed deck identifier renders not-found in place.

#### Scenario: Create a deck with a name and a format
- **WHEN** the owner submits the new-deck form with only a name and a format
- **THEN** the deck is created, the browser opens its workspace, and focus is in the Add Cards search

#### Scenario: Create a deck with create-time import
- **WHEN** the owner opens "Paste A Deck List Instead" and submits the new-deck form with a name, a format, and complete import text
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
- **WHEN** a user traverses the Deck Check bar, the Add Cards panel, the canvas and its steppers, a card's action menu, the disclosure sections, the import panel, and the delete confirmation using only the keyboard
- **THEN** every action is reachable, focus stays visible with no trap, a menu or dialog closed by Cancel or Escape returns focus to its opener, and after a confirmed deletion or removal focus moves to the next row or card, else the previous one, else the list or section heading, and the outcome is announced

#### Scenario: Follow the Playtest link
- **WHEN** the owner opens a Commander deck's workspace and activates the "Playtest" link
- **THEN** the router navigates to `/decks/{id}/playtest` by path, and the `decks` feature imports nothing from the playtest feature

#### Scenario: Show unknown ownership
- **WHEN** the workspace report arrives with unknown ownership and the owner opens "Ownership And Value"
- **THEN** the report states that ownership is unknown and still shows value, curve, color, and legality

### Requirement: Deck Card Undo
Adding copies of a card to a deck (from the Add Cards panel, a "+" stepper, or Add To Deck), removing a card from a deck, and changing a card's copies SHALL each raise a notice with Undo for that change, and only the last such change offers it. Undo MUST reverse exactly that change through the existing deck API: restore the removed entry's section, card, print, and copies; restore the earlier copies; or take away the added copies, removing the entry when the add created it. Every reversing request MUST carry `If-Match` with the deck content fingerprint the change answered ("Deck Version Precondition"), so Undo never overwrites a later change, and Undo MUST report its result in a notice. Undo MUST also be withdrawn when the workspace on screen shows a fingerprint other than the one the change answered. An Undo queued behind another change of the same tab SHALL be dropped, sending nothing, if its notice was withdrawn or replaced before it starts. Undo MUST NOT be offered for an entry without a catalog card, after the page where the change was made leaves the screen, or after the signed-in user changes. No other deck action offers Undo; outside decks, only an Add One from the catalog or from Quick Add offers it ("Add One From Catalog Detail", "Quick Add Page").

#### Scenario: Undo a removal
- **WHEN** an owner removes a card from a deck and presses Undo in the notice
- **THEN** the deck again holds that card in the same section with the same print and copies, and a success notice says it was restored

#### Scenario: Undo a copies change
- **WHEN** an owner adds one copy of a card twice and presses Undo
- **THEN** one notice with Undo was showing, and the card returns to the copies it had before the second change

#### Scenario: Undo an add that created the entry
- **WHEN** an owner adds one copy of a card the deck did not hold from the Add Cards panel and presses Undo
- **THEN** the deck no longer holds that card and a success notice says the add was undone

#### Scenario: Undo an Add To Deck from the catalog
- **WHEN** an owner adds a card to the remembered deck from a catalog page and presses Undo on that page
- **THEN** the deck again holds the copies it had before the add

#### Scenario: Undo after the deck changed elsewhere
- **WHEN** an owner adds a card to the remembered deck from a catalog page, changes the same deck in another tab, and then presses Undo on the catalog page
- **THEN** the reversing request answers `412` `deck-changed`, one failure notice says the deck changed since and the change was not undone, and the deck is as the other tab left it

#### Scenario: Withdraw Undo when the workspace shows another change
- **WHEN** an owner removes a card, changes the same deck in another tab, and returns to the first tab, whose workspace refetches
- **THEN** the notice with Undo is no longer shown

#### Scenario: Offer Undo for the last change only
- **WHEN** an owner removes one card and then removes another
- **THEN** one notice with Undo shows, and it restores the second card

#### Scenario: Report an Undo that fails
- **WHEN** the reversing request answers a conflict, a validation problem, or an unexpected problem
- **THEN** one failure notice says the change could not be undone and names how to do it by hand, the deck shows its current contents after a conflict, and no second conflict notice is shown

#### Scenario: Withdraw Undo after another deck change
- **WHEN** a notice with Undo shows and the owner then changes the commander or saves an import
- **THEN** the notice with Undo is no longer shown

#### Scenario: Offer no Undo without a catalog card
- **WHEN** an owner removes a deck entry whose catalog card is no longer available
- **THEN** the removal notice has no Undo and leaves by itself

#### Scenario: Withdraw Undo when the user changes
- **WHEN** a notice with Undo shows and the signed-in user then changes
- **THEN** the notice with Undo is no longer shown

#### Scenario: Withdraw Undo when the page leaves the screen
- **WHEN** an owner removes a card and then opens another page before pressing Undo
- **THEN** the notice with Undo is no longer shown
