## MODIFIED Requirements

### Requirement: Phone Quick Add
The phone SHALL offer an Add Cards screen, titled "Add Cards" and opened by the Collection toolbar's Add button, mirroring the web's "Quick Add Page": Finish (Print Default or Foil), Condition (Near Mint by default), and Set (Any Set) settings that stay until changed; a Card Name field that from 2 code points lists up to 8 cards limited to the set, each with a print, its print count, and the owner's copies; Return or the screen's Add button adds one copy of the option's print with the settings and keeps the field focused with its text selected; Other Prints lists the card's prints in the set, each with an Add button, whose accessible name is "Add {SET} #{number}", that adds one copy of that print with the settings; and Full Form opens the full add form for the print. Return while results for the current text are pending SHALL wait for them and add their first option, and MUST NEVER add an option from earlier text. A Foil setting on a print without a foil finish MUST add nothing and SHALL say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." Each add SHALL appear at the top of an Added This Visit list with Undo, and a successful add MUST NOT raise a notice. Undo MUST NOT scroll the list to the Card Name field, whether or not the on-screen keyboard shows.

#### Scenario: Add cards in a loop
- **WHEN** the reader types `counter` and presses Return, then types `bolt` and presses Return
- **THEN** one copy of each card's shown print is saved in Near Mint with its default finish, and the list shows the Lightning Bolt add above the Counterspell add

#### Scenario: Return before results arrive
- **WHEN** the reader types `bolt` after `counter` and presses Return while the `bolt` results are pending
- **THEN** the first `bolt` option is added and no Counterspell copy is added

#### Scenario: Refuse foil
- **WHEN** Finish is Foil and the reader adds a print with only a nonfoil finish
- **THEN** nothing is saved and the screen says the print has no foil finish

#### Scenario: Open the Add Cards screen
- **WHEN** the collection and the catalog are open and the reader taps Add in the Collection toolbar
- **THEN** a screen titled "Add Cards" opens with its Card Name field, and its main action reads "Add"

#### Scenario: Undo keeps the list's place
- **WHEN** the reader adds cards by typing, scrolls down to Added This Visit, and taps Undo on a row, with the on-screen keyboard shown or hidden
- **THEN** the row reads "Removed", the list stays where it was, and the Card Name field keeps its focus
