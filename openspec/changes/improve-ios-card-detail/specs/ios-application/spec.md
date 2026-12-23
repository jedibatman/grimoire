## ADDED Requirements

### Requirement: Show A Print On Card Detail
Tapping a print row's text on card detail (its set symbol, title, set name, release date, and prices, across the width between its image and its owned count) SHALL show that print on the same screen: the top image, the enlarged image it opens, the artist, and the print the filled Add To Collection adds SHALL become the tapped print's, and the tapped row SHALL stay where it is on the screen at every text size, so the reader stays where they are in the print list; VoiceOver focus SHALL stay on the tapped row, and VoiceOver SHALL announce the print shown. When card detail opens, the shown print SHALL be the one it opens with. The shown print's row SHALL look activated, set apart from the other rows by a background and border, and SHALL carry a "Shown" tag beside its title, or below it where there is no room; VoiceOver SHALL read that row's tag and report it as selected. A row's image SHALL still open the enlarged viewer, its add button SHALL still add, and a long press SHALL still offer Add To Collection for that row's print, none of them changing the shown print. Showing a print MUST NOT record `card_viewed` or any other usage event, MUST NOT queue a refresh, and MUST NOT change the collection.

#### Scenario: Show another print
- **WHEN** the reader opens Lightning Bolt and taps the text of a print row other than the shown one
- **THEN** the tapped row stays where it is on the screen, looks activated, is tagged Shown, and is read as selected, the row shown before is not, and above, the top image and artist are the tapped print's and Add To Collection opens for the tapped print

#### Scenario: Showing a print records nothing
- **WHEN** the reader opens a card and shows three of its prints in turn
- **THEN** the visit stores exactly one `card_viewed` event, and showing the prints stores no event

#### Scenario: The row's own controls keep their actions
- **WHEN** the reader taps a print row's image, then its add button
- **THEN** the image opens the enlarged viewer, the add button adds one copy of that print, and the shown print does not change

### Requirement: Card Legality On The Phone
Card detail SHALL show a Legality section above the print list, listing these thirteen formats in this order and with these labels: Standard, Alchemy, Pioneer, Historic, Modern, Brawl, Legacy, Timeless, Vintage, Pauper, Commander, Penny, Oathbreaker, as `catalog-management` "Catalog Card Presentation Semantics" lists them on the web. Each format SHALL show the card's status from the bundled catalog as Legal, Not legal, Restricted, or Banned; a format the catalog does not list for the card SHALL read Not legal. Legal SHALL use the success text color, Banned the danger text color, Restricted the warning text color, and Not legal the muted color, and VoiceOver SHALL read each format and its status as one element. Under the list the section SHALL say "Catalog data as of {date}." with the UTC date of the bundled catalog's source time; when that time cannot be read, the list SHALL show with no date line and no notice. The section SHALL be hidden when none of the card's prints that are not special prints, by the rule of "Catalog Card Presentation Semantics", has a release date on or before today. When the UTC date of the catalog's source time is on or before the earliest release date among those released prints, the section SHALL show, in place of the list and its date line, that legality isn't shown because the catalog data, from that date, may predate the card's release on that release date, and that an app update with newer catalog data will show it. The section MUST NOT make a network request; a price refresh does not change legality.

#### Scenario: Read a card's legality
- **WHEN** the reader opens Lightning Bolt
- **THEN** the Legality section lists the thirteen formats in order, Modern reads Legal in the success text color, Standard reads Not legal in the muted color, and the section says the catalog data date

#### Scenario: Restricted and banned
- **WHEN** the reader opens Ancestral Recall
- **THEN** Vintage reads Restricted in the warning text color and Legacy reads Banned in the danger text color

#### Scenario: A format the catalog does not list
- **WHEN** a card's legalities in the bundled catalog lack Oathbreaker
- **THEN** the list still holds Oathbreaker, reading Not legal

#### Scenario: Not yet released
- **WHEN** every print of a card that is not a special print is released after today, or has no release date
- **THEN** card detail shows no Legality section

#### Scenario: The catalog may predate the card
- **WHEN** the catalog's source time is `2026-11-27T10:06:22Z` and the earliest released print of a card that is not special was released on `2026-11-27`
- **THEN** the Legality section shows the sentence naming Nov 27, 2026 as both the catalog data date and the release date, and no list

#### Scenario: An unknown catalog data date
- **WHEN** the bundled catalog's source time cannot be read as a date and the card has a released print that is not special
- **THEN** the Legality section shows the thirteen-format list with no date line and no notice

#### Scenario: A special print does not count
- **WHEN** a card's only released prints are special prints
- **THEN** card detail shows no Legality section

## MODIFIED Requirements

### Requirement: Card Detail On The Phone
Card detail SHALL show the card's name, mana cost, type line, Oracle text of every face, and the shown print's artist, with mana symbols drawn from the bundled symbol list and no network request. The card's name SHALL start a row that ends with its mana cost, aligned to the trailing edge; a multi-face card SHALL show its full name as the heading and then one such row per face, each face's name with that face's mana cost. When a name and its mana cost do not fit side by side on one line at the reader's text size, the mana cost SHALL move below the name, aligned to the leading edge. The type line, the Oracle text, and the artist SHALL be aligned to the leading edge below. Each face's Oracle text SHALL sit in a bordered panel on the app's surface color, set apart from the screen's background. Words in text with symbols SHALL be spaced as the same words in plain text, with no extra gap between two words, so the text never looks justified; a hair of space SHALL separate a symbol from a neighboring word or symbol on its line, and no space SHALL be added at a line's start or end. Text SHALL never draw outside the space laid out for it, so Oracle text never overlaps the artist or anything else below it, at any screen width or text size. It SHALL list every print of the card, newest release first, each with its set code, collector number, set name, release date, prices, and the owner's copies of that print. Prices SHALL follow the `en-US` rules of `catalog-management` "Catalog Card Presentation Semantics": the USD prices when any exists, otherwise the EUR prices, rounded half up to two decimals. The screen SHALL state one price date, the oldest price date among the prints it shows, and SHALL add that the prices may be out of date when that date is more than 7 days ago. A print Scryfall no longer lists SHALL say so. It MUST NOT show rulings or Comprehensive Rules text.

#### Scenario: Open a card offline
- **WHEN** the reader opens Lightning Bolt with no network
- **THEN** its text and every print with prices show, the price date is the bundled catalog's, and the image shows a placeholder saying it is not downloaded

#### Scenario: Card detail without the user database
- **WHEN** the user database failed to open and the reader opens Lightning Bolt
- **THEN** every print shows its bundled prices, and the screen shows no owned count and offers nothing to add

#### Scenario: Old prices
- **WHEN** the oldest price date among the prints shown is 8 days ago
- **THEN** the screen shows that date and says the prices may be out of date, and at exactly 7 days it shows no warning

#### Scenario: Only EUR prices
- **WHEN** a print has EUR prices and no USD price
- **THEN** its row shows the EUR prices with a `€` prefix

#### Scenario: Name and mana cost on one row
- **WHEN** the reader opens Lightning Bolt at the default text size
- **THEN** the name is on the leading side and the `{R}` cost on the trailing side of the same row, and the type line, the Oracle text panel, and the artist are below, aligned to the leading edge

#### Scenario: A multi-face card
- **WHEN** the reader opens Fire // Ice
- **THEN** the heading reads "Fire // Ice", and a row for Fire ends with `{1}{R}` and a row for Ice ends with `{1}{U}`, each followed by its type line and its Oracle text panel

#### Scenario: An accessibility text size
- **WHEN** the reader opens Prodigal Pyromancer at the largest accessibility text size
- **THEN** the mana cost sits below the name, aligned to the leading edge, and no text is cut off or overlapped

#### Scenario: Words are spaced as plain text
- **WHEN** a line of Oracle text holds no symbol
- **THEN** it is as wide as the same line drawn as plain text, to within one pixel per word

#### Scenario: Long Oracle text at any width
- **WHEN** the app draws the Oracle text of Greater Morphling at any width from 300 to 400 points
- **THEN** nothing is drawn below the space laid out for the text, and the artist below it is never covered
