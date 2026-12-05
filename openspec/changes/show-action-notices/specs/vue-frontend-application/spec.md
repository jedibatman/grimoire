## ADDED Requirements

### Requirement: Visible Outcome Notices
The Vue application SHALL show an action notice for each outcome or failure that the page the reader lands on does not state: a collection card saved, deleted, or imported; a deck created, updated, or deleted; a deck card or commander added, changed, or removed; a sign-out; an emailed-link sign-in that returns to a page in the application; and a redirect that refuses or fails. A progress message MUST reach the live region only, and a message the view shows MUST NOT also raise a notice.

#### Scenario: Show a delete
- **WHEN** an owner confirms deleting a group from the collection list
- **THEN** a success notice shows the same text the live region speaks, such as "Deleted 1 copy of Wastes."

#### Scenario: Show why an administrator route redirected
- **WHEN** a signed-in non-administrator opens `/admin`
- **THEN** the browser is at `/`, and a failure notice reading "You do not have access to that page." is shown there until dismissed

#### Scenario: Show an outcome after a save redirects
- **WHEN** an owner saves a collection import, creates a deck, or signs out
- **THEN** the page the application moves to shows a success notice for that outcome

#### Scenario: Show an emailed-link sign-in
- **WHEN** a reader confirms an emailed sign-in link whose return path is a page in the application
- **THEN** that page shows a success notice reading "You are signed in."

#### Scenario: Show a failure with no home on the page
- **WHEN** a deck change answers a conflict, or a sign-out does not complete
- **THEN** a failure notice states it and stays until dismissed

#### Scenario: Keep progress out of the stack
- **WHEN** the application says "Signing out…", "Checking your session…", or another progress message
- **THEN** the live region speaks it and no notice is shown

#### Scenario: Do not repeat a message the page shows
- **WHEN** a view shows its own message for an outcome, such as the deck import panel's "Import saved" notice or a playtest table message
- **THEN** no action notice is raised for it

### Requirement: Outcome Notice Links
After a print is added to the collection from a catalog page, the success notice SHALL carry a View In Collection link, and after a card is created from the manual card form it SHALL carry a View Card link. Each link MUST open `/cards/{id}` for the group the create answered. No other notice carries a link.

#### Scenario: Open the card just added from the catalog
- **WHEN** an owner saves the add-print dialog on a catalog page and follows View In Collection in the notice
- **THEN** the browser is at that group's `/cards/{id}` page, the notice is gone, and focus is on the page's heading

#### Scenario: Open the card just created by hand
- **WHEN** an owner saves a new card from the manual card form and follows View Card in the notice
- **THEN** the browser is at `/cards/{id}` for the group the create answered and the notice is gone

#### Scenario: Carry no link on other notices
- **WHEN** an owner saves an edit to a card, deletes a group, or saves an import
- **THEN** the success notice has no link

### Requirement: Deck Card Undo
Removing a card from a deck and changing a card's copies SHALL each raise a notice with Undo for that change, and only the last such change offers it. Undo MUST restore the removed entry's section, card, print, and copies, or the earlier copies, through the existing deck API, and MUST report its result in a notice. Undo MUST NOT be offered for an entry without a catalog card, after the deck canvas leaves the screen, or after the signed-in user changes. No other action offers Undo.

#### Scenario: Undo a removal
- **WHEN** an owner removes a card from a deck and presses Undo in the notice
- **THEN** the deck again holds that card in the same section with the same print and copies, and a success notice says it was restored

#### Scenario: Undo a copies change
- **WHEN** an owner adds one copy of a card twice and presses Undo
- **THEN** one notice with Undo was showing, and the card returns to the copies it had before the second change

#### Scenario: Offer Undo for the last change only
- **WHEN** an owner removes one card and then removes another
- **THEN** one notice with Undo shows, and it restores the second card

#### Scenario: Report an Undo that fails
- **WHEN** the reversing request answers a conflict, a validation problem, or an unexpected problem
- **THEN** one failure notice says the change could not be undone and names how to do it by hand, the deck shows its current contents after a conflict, and no second conflict notice is shown

#### Scenario: Withdraw Undo after another deck change
- **WHEN** a notice with Undo shows and the owner then adds a card from search or changes the commander
- **THEN** the notice with Undo is no longer shown

#### Scenario: Offer no Undo without a catalog card
- **WHEN** an owner removes a deck entry whose catalog card is no longer available
- **THEN** the removal notice has no Undo and leaves by itself

#### Scenario: Withdraw Undo when the user changes
- **WHEN** a notice with Undo shows and the signed-in user then changes
- **THEN** the notice with Undo is no longer shown

#### Scenario: Withdraw Undo when the deck leaves the screen
- **WHEN** an owner removes a card and then opens another page before pressing Undo
- **THEN** the notice with Undo is no longer shown
