Status: drafted 12/16/2026 from the owner's answers on `ios-symbols-prints-decisions`; plan review closed after three rounds (design, Review Record); approved by the Repository Owner on 12/16/2026.

Rules for every group:
- Every path, name, value, string, and signature is in the design's Global Constraints and Interfaces. A builder who needs one the design does not give, or finds the code differs from Interfaces Consumed, stops and reports it.
- Write the failing test first in every task that names one, and run it to see it fail.
- `GrimoireDataTests/…` means `src/ios/Packages/GrimoireData/Tests/GrimoireDataTests/…`; `GrimoireData/…` means `src/ios/Packages/GrimoireData/Sources/GrimoireData/…`; app paths are under `src/ios/`.
- No new dependency. No test touches the network: the script test injects `fetch` and `sleep`, and the app's tests read only the bundle and the image cache's injected transport.
- Never hand-edit a file under `Symbols.xcassets` or the lock; only `pnpm ios:symbols` writes them.
- Before each commit: `pnpm check:naming`, `pnpm test:scripts`, `pnpm ios:test`, and `pnpm check:write-set`. Commit the group's code, evidence, and ticked tasks together, unsigned.
- Groups 2 to 6 are built in order by one contributor on `change/add-ios-symbol-and-print-images/a` (design, Decision 8). Each group has an independent review at its tier before the next starts.

Review tiers: group 2 T3 (a network script that deletes and replaces committed folders, and a repository check that gates `pnpm test:scripts` and so CI); group 3 T2 (exported signatures); group 4 T1 (views); group 5 T1 (views and image loading through the existing cache); group 6 T1 (documents and copy); group 7 (whole change) T3.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate add-ios-symbol-and-print-images --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks the decisions against the owner's answers, the spec delta against `openspec/specs/ios-application/spec.md`, the symbol rules against `src/ios/Grimoire/Components/ManaSymbolsText.swift` and the web's `ManaSymbols.vue` and `SetBadge.vue`, the image rules against `CardImageCache`, and the write set against every path these tasks name
- [x] 1.3 The Repository Owner approves the plan; record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim add-ios-symbol-and-print-images`, and cut `change/add-ios-symbol-and-print-images/a` in its own worktree

## 2. Symbol Images Script And Committed Images

Review tier: T3. Produces `pnpm ios:symbols`, `Symbols.xcassets`, and the lock.

- [x] 2.1 `scripts/ios/fixtures/symbol-images/`: a seed pair (`symbology_seed.json` with three symbols including `{W/U}` and `{½}`, `sets_seed.json` with three sets two of which share one icon URL with different version queries) and their SVG bodies, plus bodies that fail each SVG check, a body whose root already has `width`, and a body whose `viewBox` is not square
- [x] 2.2 `scripts/ios/symbol-images.test.mjs`, failing first, then `scripts/ios/symbol-images.mjs` exporting `writeSymbolImages({ seedDir, assetDir, lockPath, fetch, sleep, force })` and `checkSymbolImages({ seedDir, assetDir, lockPath })`, with a CLI that runs one or the other (`--check`, `--force`). Cases, all with injected `fetch` and `sleep`: the fixture seed writes exactly the Asset Catalog Layout, the Natural Size attributes (`width="32" height="32"` for a square `viewBox`, `32` by `17.143` for `0 0 28 15`), and the lock of Global Constraints, byte for byte; a second run makes no request and changes no byte; `--force` requests every file again; shared set icons give one image; requests are one at a time, each started at least 100 ms after the last, with the two headers; a URL on another host, `http`, a redirect, a non-2xx status, a timeout, and each SVG check failure, a root with `width`, and a bad `viewBox` fail the run naming the file and leave the asset folders and lock unchanged; a failure injected after the new folders are staged (before the renames) leaves the committed folders and lock unchanged and no staging folder behind; an image the seed no longer names is removed; `checkSymbolImages` reports a missing image, an extra image, changed bytes, a changed seed hash, and passes on the written fixture
- [x] 2.3 Add `"ios:symbols": "node scripts/ios/symbol-images.mjs"` to `package.json`
- [x] 2.4 Add a case to `symbol-images.test.mjs` that runs `checkSymbolImages` over the real `src/catalog-seed/mtg`, `src/ios/Grimoire/Resources/Symbols.xcassets`, and `src/ios/Config/symbol-images.lock.json`, failing with a message naming `pnpm ios:symbols`; then run `pnpm ios:symbols` once (the only network step of the change) and `pnpm check:naming` over its output (if it reports a hit inside an SVG, add `.svg` to `dataExtensions` in `scripts/naming/terms.json`), and commit them. Record in the Build Record the file count (84 and 369, per Global Constraints), total bytes, and duration
- [x] 2.5 Build the app with `pnpm ios:test` and confirm the asset catalog compiles all 453 images (the four CoreSVG errors of the design's Context are expected; any other `actool` warning or error stops the group for the owner, design Decision 2); view the four named set symbols in the simulator and confirm they draw correctly; record the app's size before and after in the Build Record

## 3. Symbol Table In `GrimoireData`

Review tier: T2. Produces `CardSymbol`, `SymbolSegment`, `CatalogSymbolTable`, `SymbolImageName`, and `CatalogSearch.symbolTable()`.

- [x] 3.1 `GrimoireDataTests/Symbols/SymbolImageNameTests.swift`, failing first, then `GrimoireData/Symbols/SymbolImageName.swift`. Cases: `W.svg`, `WU.svg`, `HALF.svg` and `1000000.svg` on `/card-symbols/` give `CardSymbols/…`; `/sets/m10.svg?1796014800` gives `SetIcons/m10`; `http`, another host, another path, a stem with `.` or `/`, a 33-character stem, and nil give nil
- [x] 3.2 `GrimoireDataTests/Symbols/CatalogSymbolTableTests.swift`, failing first, then `GrimoireData/Symbols/CatalogSymbolTable.swift`. Carry over every case of `src/ios/GrimoireTests/Components/ManaSymbolsTextTests.swift` against `segments` and `spokenText` (unknown symbols keep their text, text around symbols is kept, adjacent symbols are read apart by commas, an unclosed brace stays text), plus the new cases: line breaks pass through unchanged; `{w}` stays text when only `{W}` is listed; `symbol("{T}")` returns its English and image name; `setImageName(for: "M10")` and `"m10"` give `SetIcons/m10`; an unknown set gives nil
- [x] 3.3 `GrimoireDataTests/Symbols/CatalogSymbolsReadTests.swift`, failing first, then `GrimoireData/Symbols/CatalogSearch+Symbols.swift`. Over the search fixture catalog, whose existing `{R}` and `{G}` symbol rows and two of its existing sets gain `svg_uri` and `icon_svg_uri` values in `SearchFixture.swift` (no new rows, so `SearchOptionsTests`' exact symbol check still passes), and one set keeps a null icon and one gets an `http` icon URL: `symbolTable()` holds every row of `symbols` with its English and image name, maps every set with an icon, and leaves a set with a null or foreign icon URL out
- [x] 3.4 Evidence: `pnpm ios:test` passes; record the `GrimoireDataTests` counts in the Build Record

## 4. Symbol Views And Their Use

Review tier: T1. Consumes group 3. Produces `SymbolText`, `SymbolImage`, `SetSymbol`, and `FlowLayout.swift`.

- [x] 4.1 Move `FlowLayout` unchanged from `Grimoire/Components/ManaSymbolsText.swift` to `Grimoire/Components/FlowLayout.swift`
- [x] 4.2 `GrimoireTests/Components/Symbols/SymbolViewsTests.swift`, failing first, then `Grimoire/Components/Symbols/SymbolText.swift`, `SymbolImage.swift`, and `SetSymbol.swift` (design, Decision 4 and the App Target interfaces). Cases, through the statics: `SymbolImage.height(textStyle:dynamicTypeSize:)` for `.body` and `.subheadline` at `.large` and `.accessibility3` equals `UIFont.preferredFont(forTextStyle:compatibleWith:)`'s point size for that size; `SymbolImage.rendering` gives `.image("CardSymbols/R")` for `{R}`, `.capsule("R")` for a `{R}` whose image name the bundle lacks, and `.capsule` for a nil image name; `SetSymbol.imageName` gives `SetIcons/m10` for `M10` and nil for an unknown set. The spoken label and set-symbol hiding are checked by the UI test, task 5.5
- [x] 4.3 Replace `ManaSymbolsText` in `Grimoire/Search/CatalogSearchView.swift` (`.subheadline`) and `Grimoire/Search/CardDetailView.swift` (`.body`), with `CatalogSearchModel` and `CardDetailModel` loading `symbolTable` where they load `symbols` today; update `GrimoireTests/Search/CatalogSearchModelTests.swift` and `CardDetailModelTests.swift` for the renamed member, failing first
- [x] 4.4 `Grimoire/Search/SearchFilterSheet.swift`: each colour toggle shows `SymbolImage` in place of its letter, keeping its accessibility label; the sheet takes the table from `CatalogSearchView`
- [x] 4.5 Delete `Grimoire/Components/ManaSymbolsText.swift` and `GrimoireTests/Components/ManaSymbolsTextTests.swift`; `grep -rn "ManaSymbolsText" src/ios` finds nothing
- [x] 4.6 Evidence: `pnpm ios:test` passes; record counts and a simulator screenshot of Lightning Bolt's detail and of a search row in the Build Record

## 5. Print Thumbnails And Set Symbols

Review tier: T1. Consumes groups 3 and 4. Produces `PrintThumbnail` and `CardImageView.Style`.

- [x] 5.1 `GrimoireTests/Components/CardImageViewTests.swift`, failing first, then `CardImageView`'s `style` (design, Decision 5): `placeholderLines(style: .compact, …)` is empty online and offline; `.full` gives the name, plus "Image not downloaded." offline, as today
- [x] 5.2 `Grimoire/Components/PrintThumbnail.swift` (56 points wide, `small` front image, `.compact`, a borderless button when `onTap` is given with the label `Image of {title}`), then card detail: `PrintRowView` starts with the thumbnail and puts `SetSymbol` before the title; the prints sit in a `LazyVStack`; the enlarged viewer opens for the tapped print with the `large` image and the title `{card name}, {SET} #{number}` (replace `viewingImage` with one `fullScreenCover(item:)` over `ViewedImage`, set by the top image as today or by a thumbnail)
- [x] 5.3 `Grimoire/Collection/ChoosePrintingSheet.swift`: each row becomes an `HStack` of two sibling borderless buttons, never nested: the thumbnail, opening the sheet's own `fullScreenCover(item:)` viewer, and the rest of the row (`SetSymbol` and today's text), which chooses as today; the sheet loads the symbol table once in its own `.task {}`
- [x] 5.4 `GrimoireTests/SymbolImagesTests.swift` (the host app bundles the real catalog), failing first until group 2's images are in the bundle: for every row of the bundled catalog's `symbols` and every set with an icon, `imageName` is non-nil, `UIImage(named:)` finds it, and drawing it into a 32×32 bitmap leaves at least one pixel with alpha above zero
- [x] 5.5 `GrimoireUITests/SymbolsAndPrintsTests.swift`, in the offline UI test mode: open Prodigal Pyromancer; its mana cost element reads "two generic mana, one red mana" and its Oracle text element's label starts with "tap this permanent"; no set symbol is an accessibility element; open Lightning Bolt; the first print row has an element labelled `Image of {SET} #{number}`; tapping it opens the viewer with the matching title and Done closes it; Add One on that row still adds (the owned count reads 1); in Choose Printing for a group, tapping a row's text chooses the print
- [x] 5.6 `GrimoireTests/Search/PrintThumbnailLoadingTests.swift`, failing first: host `CardDetailView` for Lightning Bolt (79 prints in the bundled catalog) in a `UIHostingController` sized to a phone screen, with `.environment(appModel)` for an `AppModel` built with `userDatabase: { try .inMemory() }`, an in-memory event log, `networkStatus` available, a temporary `imageDirectory`, and a `refreshTransport` that counts requests to `cards.scryfall.io` and answers each with a small JPEG and answers every other host (the card's price refresh) with `URLError(.notConnectedToInternet)`; wait until the image request count has not changed for 1 second (at most 10 seconds); then fewer than 79 image requests were made, and every one other than the top image's `normal` URL is a `small` URL; set the hosted `UIScrollView`'s `contentOffset` to its end, wait the same way, and the count has risen
- [x] 5.7 Evidence: `pnpm ios:test` passes; record counts and screenshots of card detail's prints and Choose Printing in the Build Record

## 6. Notices And Documents

Review tier: T1.

- [x] 6.1 `scripts/ios/about-notice.test.mjs`, failing first: a case that the app's Scryfall notice says the symbol images bundled in the app come from Scryfall and the Wizards notice names set symbols; then `Grimoire/Settings/AboutNotice.swift` as App Strings give them; `pnpm test:scripts` passes
- [ ] 6.2 `README.md` Data And Trademarks: add `src/ios/Grimoire/Resources/Symbols.xcassets` (and its lock) to the Scryfall data list, add set symbols to the Wizards line, and say the app bundles the mana and set symbol images
- [ ] 6.3 `docs/development/ios.md`: a "Symbol Images" section (what `pnpm ios:symbols` does, when to run it, `--check`, `--force`, that the script test fails after a seed refresh until it runs, and that a run stopped between its folder renames is undone with `git restore src/ios/Grimoire/Resources/Symbols.xcassets`), the Components row naming `Symbols/` and `PrintThumbnail`, and the image sizes line naming `small` in print rows
- [ ] 6.4 `docs/architecture.md` iPhone App: symbols are bundled vector images drawn by one layer, and the Card images bullet names `small` thumbnails in print lists and Choose Printing
- [ ] 6.5 `pnpm run check:docs`, `pnpm run check:openspec`, `pnpm check:naming`, `pnpm test:scripts`

## 7. Whole-Change Review And Acceptance (Orchestrator)

Review tier: T3.

- [ ] 7.1 Whole-branch review at T3 by fresh reviewers, including `openspec-verify-change`; fix and rereview until no material findings remain; record it in the Review Record
- [ ] 7.2 Acceptance: `pnpm ios:test`, `pnpm test:scripts`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm exec openspec validate add-ios-symbol-and-print-images --strict`, and `git diff --check` pass; record each in the Build Record
- [ ] 7.3 Merge into `main`, archive with spec sync, and ask the owner to install from a `main` build and check symbols, set symbols, and print thumbnails on the phone; record the result
