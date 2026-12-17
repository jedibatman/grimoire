## Why

The Repository Owner installed a `main` build on an iPhone 15 Pro on 12/17/2026 (the phone check of `add-ios-symbol-and-print-images`) and sent back feedback on card detail:

- "Sometimes it looks like the oracle text overlaps the artist name. The oracle text should be placed in a container for higher contrast."
- "card legality is not present"
- "I would prefer something more aligned with the typical card layout where the name is left, the mana cost is right, and then the rest is fine to be left justified"
- Tapping a print row anywhere but its image or Add One does nothing.

On the decisions page of 12/17/2026 the owner split the phone feedback into four changes (card detail, image viewer, add buttons, look and feel) and settled this one's choices: a print row tap shows that print on the same screen ("Show That Print"), and Legality lists the web's 13 formats with the web's labels, status words, colors, and release gating (design, Decisions 1 and 2).

**Status: approved by the owner 12/17/2026 (plans page version 4); build waits for the owner's go-ahead.**

## What Changes

- **Header.** The card's name starts a row that ends with its mana cost, right-aligned; a multi-face card keeps its full name as the heading and gets one such row per face. When a name and its cost do not fit side by side, the cost moves under the name, so the row works at accessibility text sizes. The type line and the rest stay left-aligned.
- **Oracle text panel.** Each face's Oracle text sits in a bordered panel on the app's surface color, the design system's flat panel.
- **The overlap.** The owner saw Oracle text over the artist; the cause is not yet known. The leading hypothesis is that `FlowLayout`, which lays out the words and symbols of Oracle text and mana costs, re-arranges its rows for the width it is placed in rather than the width it measured at, but the plan review's experiments did not reproduce that. A rendering test first draws card detail's real text block on the simulator across widths and text sizes. If it shows the overlap, the cause is fixed with that test as proof; if not, no speculative layout change ships, the test stays as a guard, and the owner's phone check asks for the card where they saw it.
- **Word gaps.** Each word of symbol text keeps its own trailing space and the layout adds two points more, so gaps are about one and a half spaces wide and lines wrap early. Words now get only their own space, and a symbol a hair of space from its neighbors, so search costs keep their look.
- **Legality.** A Legality section before the print list: the web's 13 formats in the web's order, each Legal, Not legal, Restricted, or Banned in the web's colors, with the catalog's data date. It is hidden until one of the card's gameplay prints is released, and says why it is withheld when the bundled catalog may predate the card's release, as the web does.
- **Show a print.** Tapping a print row, outside its image and add button, makes it the shown print: the top image, artist, and Add To Collection switch to it, the row looks activated and is tagged Shown and read as selected, and the screen stays where it is (the owner's answer of 12/17/2026). It records no usage event.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: changes "Card Detail On The Phone" (header row, Oracle text panel, plain word spacing, no overflow, the shown print's artist); adds "Show A Print On Card Detail" and "Card Legality On The Phone".

## Impact

- **New:** `GrimoireData/Legality/` (the 13 formats, status words, release gating, and the catalog read of a card's first gameplay release) with its tests; the app's `Components/SurfacePanel.swift`, `Search/CardNameRow.swift`, `Search/CardTextSection.swift`, and `Search/CardLegalityView.swift`; `CardTextOverflowTests`, `SymbolTextSpacingTests`, `FlowLayoutTests`, and the `CardDetailTests` UI test file.
- **Changed:** `Components/FlowLayout.swift` (separate row and line spacing, and the overflow fix only if the rendering test proves its cause), `Components/Symbols/SymbolText.swift` (word gaps), `Search/CardDetailModel.swift` (shown print, legality), `Search/CardDetailView.swift`, the existing UI test lines that read a print row's title and its images, `README.md`, `docs/architecture.md`, and `docs/development/ios.md`.
- **Unchanged:** the bundled catalog's schema and build (legalities and release dates already ship in it), `user.sqlite` (no migration), usage events, the image viewer, the add buttons' labels, search rows' look (their mana costs are symbols only), and the web app.
- **Dependencies:** none.
