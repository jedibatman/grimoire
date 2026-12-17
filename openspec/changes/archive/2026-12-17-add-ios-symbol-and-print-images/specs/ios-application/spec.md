## ADDED Requirements

### Requirement: Card And Set Symbols On The Phone
The app SHALL draw every card symbol of the bundled catalog's symbol list, and every set's symbol, from vector images bundled in the app, and MUST NOT request a symbol image over the network. The bundled images SHALL be Scryfall's SVGs named by the seed bundle's symbol and set files, each with a natural size added to its root element, committed to the repository with a lock file that records each image's source link, the SHA-256 of the file as served, and the SHA-256 of the committed file; a script test run by `pnpm test:scripts` SHALL fail when an image the seed names is missing, an image the seed does not name is present, or an image's bytes differ from the lock. One symbol layer SHALL decide how a symbol is drawn and read aloud, and every screen that shows a symbol SHALL use it: the mana cost in search results, the mana cost and Oracle text on card detail, the colour choices of the search filters, and the set symbols of card detail's print list and the Choose Printing sheet. In text, a symbol SHALL be as tall as the text's point size at the reader's text size and keep its own proportions, and the text SHALL keep its line breaks and wrap between words. Every symbol SHALL stay legible in light and dark mode: a symbol drawn only in dark colours SHALL be tinted with the app's strong text colour. A symbol in text SHALL be read by VoiceOver as its English text from the symbol list; a colour choice keeps its colour name. Text in braces that is not in the symbol list SHALL stay as written; a listed symbol whose image the app lacks SHALL show as its text in a capsule. A set symbol SHALL be decorative, beside the set code that names it, and a set without an image SHALL show its code instead.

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

### Requirement: Print Images In Print Lists
Each print row on card detail and in the Choose Printing sheet SHALL show the print's front-face image at Scryfall's `small` size, aspect-fit and never cropped, and its set symbol. The image SHALL load through the card image cache only when the row is shown, under that cache's rules. Tapping the image SHALL open that print's `large` image in the enlarged viewer; tapping elsewhere in a Choose Printing row SHALL still choose the print, and a card detail row's Add One SHALL still add one copy. A print with no image, or whose image is not cached while the phone is offline, SHALL show a blank card-shaped placeholder in the row and MUST NOT show an error.

#### Scenario: Compare prints
- **WHEN** the reader opens Lightning Bolt online and scrolls its prints
- **THEN** each row on screen displays its print's small image and set symbol, and rows far below the screen download nothing

#### Scenario: Enlarge one print
- **WHEN** the reader taps the image of one print row
- **THEN** the enlarged viewer opens with that print's large image

#### Scenario: Choose a print by its image
- **WHEN** the reader opens Choose Printing for a group and taps a row outside its image
- **THEN** the row's print is chosen, as before this change

#### Scenario: Offline without cached images
- **WHEN** the reader opens a card's prints with no network and nothing cached
- **THEN** each row shows a blank placeholder and its text, prices, and Add One

## MODIFIED Requirements

### Requirement: Card Image Cache
The app SHALL load a card image from the image link the catalog or a refresh gives only when a screen shows it, and SHALL keep downloaded images on disk in its caches folder. When the cache exceeds 300 MB it SHALL delete the least recently used images until at most 240 MB remain. At most 4 images SHALL download at once. A missing or failed image SHALL show a placeholder and MUST NOT show an error; the placeholder SHALL show the card's name, and when the phone is offline SHALL say the image is not downloaded, except a print thumbnail in a print list, whose placeholder is blank. Images MUST be shown whole, never cropped, so the artist and copyright line stay visible. Settings SHALL show the cache's size and SHALL let the reader clear it after a confirmation.

#### Scenario: View a card twice
- **WHEN** the reader views a card online and later views it again offline
- **THEN** the second view shows the image from the cache with no request

#### Scenario: The cache passes its cap
- **WHEN** a download brings the cache above 300 MB
- **THEN** the least recently used images are deleted until the cache holds at most 240 MB, and the image just downloaded is kept

#### Scenario: Clear the cache
- **WHEN** the reader clears the image cache and confirms
- **THEN** every cached image is deleted and the collection is unchanged

#### Scenario: A missing image
- **WHEN** card detail shows a card whose image is not cached while the phone is offline
- **THEN** the card's image shows a placeholder with its name and "Image not downloaded.", and each print thumbnail shows a blank placeholder


### Requirement: Data And Trademark Notices In The App
The app SHALL have an About Grimoire screen that states: that card data and prices, and the mana and set symbol images bundled in the app, come from Scryfall, that card images load from Scryfall on view, and that Grimoire is not produced by or endorsed by Scryfall; that Magic: The Gathering names, card text, mana symbols, set symbols, and other game content belong to Wizards of the Coast; Wizards of the Coast's Fan Content Policy notice, verbatim as in the README's `Data And Trademarks` section; and that the MIT license covers only Grimoire's own code and documentation. A script test run by `pnpm test:scripts` SHALL fail when the app's Fan Content Policy notice or Scryfall non-endorsement sentence differs from the README's.

#### Scenario: Read the notices
- **WHEN** the reader opens About Grimoire
- **THEN** the screen shows the Scryfall, Wizards of the Coast, Fan Content Policy, and license notices, and says the symbol images come from Scryfall

#### Scenario: The README notice changes
- **WHEN** the README's Fan Content Policy notice changes and the app's does not
- **THEN** `pnpm test:scripts` fails
