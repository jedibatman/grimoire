## MODIFIED Requirements

### Requirement: Design System On The Phone
The app's colours SHALL be asset-catalog colour sets, and its spacing, padding, radii, stripe and focus widths, control height, elevation, and motion SHALL be Swift constants, all generated from the palette and foundations blocks of `src/frontend/src/app/styles.css`, with light and dark values from the light and dark palette blocks. A script test run by `pnpm test:scripts` SHALL fail when a committed generated file differs from what the generator writes. Text SHALL use Dynamic Type text styles by a fixed mapping from the web's type tokens. Display headings, card names set as headings, and the navigation bar's large and inline screen titles SHALL use the system font at semibold weight, and other text SHALL use the system font; the app MUST NOT use the system serif design, although the web's headings keep its serif family. Labels SHALL follow the web's interface copy conventions: Title Case labels and sentence-case sentences.

#### Scenario: A web palette colour changes
- **WHEN** a palette value in `styles.css` changes and the generated colour sets are not regenerated
- **THEN** `pnpm test:scripts` fails and names the drift

#### Scenario: The reader uses a larger text size
- **WHEN** the reader raises the system text size
- **THEN** every label and heading in the app grows with it

#### Scenario: Headings use the system font
- **WHEN** the reader opens Lightning Bolt's card detail from Search
- **THEN** the screen title, the card name, and the Prints heading are set in the system font at semibold weight, not in the system serif

### Requirement: Card And Set Symbols On The Phone
The app SHALL draw every card symbol of the bundled catalog's symbol list, and every set's symbol, from vector images bundled in the app, and MUST NOT request a symbol image over the network. The bundled images SHALL be Scryfall's SVGs named by the seed bundle's symbol and set files, each with a natural size added to its root element, committed to the repository with a lock file that records each image's source link, the SHA-256 of the file as served, and the SHA-256 of the committed file; a script test run by `pnpm test:scripts` SHALL fail when an image the seed names is missing, an image the seed does not name is present, or an image's bytes differ from the lock. One symbol layer SHALL decide how a symbol is drawn and read aloud, and every screen that shows a symbol SHALL use it: the mana cost in search results, the mana cost and Oracle text on card detail, the colour choices of the search filters, and the set symbols of card detail's print list and the Choose Printing sheet. In text, a symbol SHALL be as tall as the text's point size at the reader's text size and keep its own proportions, and the text SHALL keep its line breaks and wrap between words. Every symbol SHALL stay legible in light and dark mode: a symbol drawn only in dark colours SHALL be tinted with the app's strong text colour. A symbol in text SHALL be read by VoiceOver as its English text from the symbol list; a colour choice keeps its colour name. Text in braces that is not in the symbol list SHALL stay as written; a listed symbol whose image the app lacks SHALL show as its text in a capsule. A set symbol SHALL be decorative, beside the set code that names it, on the set badge colour, which is the same in light and dark mode. A set symbol SHALL be drawn in its print's rarity tint, with case ignored: an uncommon print's in the palette's uncommon tint (silver), a rare print's in the rare tint (gold), and a mythic print's in the mythic tint (orange-red); a common, special, or bonus print's, and that of a print with any other rarity or none, SHALL be drawn in the set badge text colour. Each rarity tint SHALL reach at least 3:1 against the set badge colour. A set without an image SHALL show its code instead, in the set badge text colour whatever the rarity.

#### Scenario: Mana cost and rules text
- **WHEN** the reader opens a card whose mana cost is `{2}{R}` and whose Oracle text holds `{T}`
- **THEN** the cost shows the generic 2 and red mana symbols and the text shows the tap symbol, VoiceOver reads "two generic mana, one red mana" for the cost, and no request is made

#### Scenario: Every symbol has an image
- **WHEN** the app's tests draw every symbol in the bundled catalog's symbol list and every set's symbol
- **THEN** each one draws a non-empty image from the app bundle

#### Scenario: A black symbol in dark mode
- **WHEN** the phone is in dark mode and the app draws `{CHAOS}`, which Scryfall draws only in black
- **THEN** `{CHAOS}` shows in the app's strong text colour and stands out from the dark background

#### Scenario: Text that is not a symbol
- **WHEN** Oracle text holds `{w}`, which is not in the symbol list
- **THEN** it shows as `{w}`

#### Scenario: The seed adds a symbol
- **WHEN** the seed bundle's symbol file names a symbol whose image is not committed
- **THEN** `pnpm test:scripts` fails until `pnpm ios:symbols` adds it

#### Scenario: Set symbols show rarity
- **WHEN** the reader opens, in light or dark mode, the card detail of a card whose print list holds a mythic, a rare, an uncommon, and a common print
- **THEN** each of those rows' set symbol sits on the light set badge, the mythic one in the mythic tint, the rare one in the rare tint, the uncommon one in the uncommon tint, and the common one in the set badge text colour, and VoiceOver reads none of them

#### Scenario: Choose Printing shows rarity too
- **WHEN** the reader opens Choose Printing for a group and a listed print is rare
- **THEN** that row's set symbol is drawn in the rare tint
