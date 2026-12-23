## ADDED Requirements

### Requirement: Set Symbol Rarity Tint
The set badge SHALL draw a print's set symbol in the print's rarity tint on the catalog's print rows, the catalog detail's featured print, and the collection card form's catalog print. With case ignored, an uncommon print's symbol SHALL be drawn in `--rarity-uncommon`, a rare print's in `--rarity-rare`, and a mythic print's in `--rarity-mythic`; a common, special, or bonus print's symbol, that of a print with any other rarity or none, and that of a badge given no rarity SHALL be drawn in its own colors. A set without a symbol image SHALL show its code in `--set-badge-text` whatever the rarity. The three rarity tokens and `--set-badge-bg` SHALL each have one value in every palette block, and the palette test MUST fail when a rarity token is below 3:1 against `--set-badge-bg`. The symbol SHALL load only as an image from the link the API gives, under the shell's `img-src` policy for catalog images, and the badge SHALL stay hidden from assistive technology. A browser that cannot apply the tint SHALL show the symbol untinted.

#### Scenario: Rarity on catalog print rows
- **WHEN** a signed-in user opens Lightning Bolt's catalog detail
- **THEN** the set symbol of its mythic print row is drawn in `--rarity-mythic`, its rare row's in `--rarity-rare`, its uncommon row's in `--rarity-uncommon`, and its common row's in the symbol's own colors

#### Scenario: Rarity on the featured print and the collection form
- **WHEN** a signed-in user opens a mythic print's detail page and its add-to-collection form
- **THEN** the featured print's set badge and the form's print badge are both marked mythic

#### Scenario: The tint keeps its contrast
- **WHEN** a contributor sets a rarity token to a color below 3:1 against `--set-badge-bg`, or gives a rarity token a different value in the dark blocks
- **THEN** the frontend's palette test fails and names the token

#### Scenario: How a tinted symbol loads
- **WHEN** a page shows tinted set badges
- **THEN** each symbol is requested only from its `icon_svg_uri`, as an image, and no other request is made for it
