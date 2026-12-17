## Why

The Repository Owner ran the phone check of `add-ios-catalog-and-collection` on a `main` build on 12/16/2026. Everything passed, and two visual asks came back:

1. Mana symbols, and Magic's other card symbols, show as letters in capsules (`{T}` shows a capsule holding `T`). The owner wants the real symbols, as the web shows them, drawn by one part of the app that owns every symbol rendering.
2. Card detail lists every print with Add One, but no print shows its image, so picking the right print is hard. The same is true of the Choose Printing sheet.

The owner answered six questions on the agent-office page `ios-symbols-prints-decisions` (version 2, 12/16/2026; design, Decisions 1 to 6): commit the symbol images to the repository, show a small thumbnail in each print row that opens the enlarged image, use it in Choose Printing too, build one symbol layer used everywhere, and add set symbols now.

**Status: drafted 12/16/2026 from the owner's answers; plan review closed after three rounds with no further material findings (design, Review Record); approved by the Repository Owner on 12/16/2026.**

## What Changes

- **Bundled symbol images.** A new script, `pnpm ios:symbols`, reads the seed bundle's symbol and set files, downloads the 84 card symbol SVGs and the 369 distinct set symbol SVGs from `svgs.scryfall.io`, checks each one, gives each a 32-point natural size so Xcode's raster backups stay small, and writes them to a new asset catalog, `src/ios/Grimoire/Resources/Symbols.xcassets`, with a lock file recording each image's source and SHA-256. Xcode turns the SVGs into vector images when it builds the app, so the app draws them offline and never fetches a symbol. The images are committed, like the seed bundle; a script test fails when the committed images, the lock, and the seed disagree.
- **One symbol layer.** `GrimoireData` gains a symbol table read from the bundled catalog: each card symbol's English label and image name, each set's symbol image name, and the one rule that splits text into words and symbols. The app gains three views on it: symbols inside text, one symbol alone, and a set symbol badge. Every place that draws a symbol uses them: the mana cost in search rows, the mana cost and rules text on card detail, and the search filter's colour toggles. A symbol whose image is missing falls back to today's capsule; text in braces that is not a catalog symbol stays as written.
- **Print thumbnails.** Each print row on card detail shows the print's `small` Scryfall image (146×204) and its set symbol; tapping the thumbnail opens that print's `large` image in the enlarged viewer. Choose Printing's rows show the same thumbnail and set symbol. Thumbnails load through the existing `CardImageCache` with its download and storage rules unchanged: `https` on `cards.scryfall.io` only, at most 4 downloads at once, the 300 MB cap.
- **Notices.** The About screen and the README's Data And Trademarks section say the bundled symbol images come from Scryfall and belong to Wizards of the Coast.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: adds "Card And Set Symbols On The Phone" and "Print Images In Print Lists"; changes "Card Image Cache" (a print thumbnail's placeholder is blank) and "Data And Trademark Notices In The App" (names the bundled symbol images).
- `current-state-documentation`: changes "Third-Party Data Notice And Security Policy" (the README's list of Scryfall data names the iPhone app's symbol images and their lock).

## Impact

- **New:** `scripts/ios/symbol-images.mjs` with its test and fixtures; `src/ios/Grimoire/Resources/Symbols.xcassets/**` (453 image sets); `src/ios/Config/symbol-images.lock.json`; `GrimoireData/Symbols/` with its tests; the app's `Components/Symbols/` views, `Components/FlowLayout.swift`, and `Components/PrintThumbnail.swift`; one UI test file.
- **Replaced:** `Components/ManaSymbolsText.swift` and its test, by the symbol layer.
- **Changed:** card detail, catalog search, the search filter sheet, Choose Printing, `CardImageView` (a compact placeholder), the About notice, `package.json` (one script), `README.md`, `docs/development/ios.md`, and `docs/architecture.md`.
- **Unchanged:** the bundled catalog's schema and build, `user.sqlite` (no migration), usage events, the image cache's download and storage rules, the web app, and the `grimoire-app` project.
- **Dependencies:** none. The SVGs compile with Xcode's own asset catalog tool; GRDB stays the only third-party Swift dependency.
