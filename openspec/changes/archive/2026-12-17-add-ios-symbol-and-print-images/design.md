## Context

`add-ios-catalog-and-collection` (archived 12/16/2026) drew mana symbols as capsules holding the symbol's text (its Decision 5: "no SVG is fetched") and showed no image in print lists (its Decision 6: "lists show no image"). The owner's phone check of a `main` build on 12/16/2026 passed and asked for the real symbols and for print images. This change revises those two decisions for the phone and nothing else.

What exists today:

- **Symbols.** The bundled catalog's `symbols` table holds Scryfall's whole symbology: 84 symbols (mana, hybrid, two-hybrid, colorless hybrid, Phyrexian, tap, untap, energy, snow, half, infinity, CHAOS, planeswalker, ticket, `{A}`, `{D}`, `{H}`, `{L}`, `{HR}`, `{HW}`, `{X}`, `{Y}`, `{Z}`, and numbers to 1,000,000), each with `english` and `svg_uri` on `https://svgs.scryfall.io/card-symbols/`. The 120,276 cards of the seed use 74 of them; the only other text in braces is `{w}`, `{u}`, `{b}`, `{r}`, `{g}` on one card. One app view, `Components/ManaSymbolsText.swift`, splits text into words and symbols and draws each symbol as a capsule; it is used for the mana cost in search rows (`.typeSmall`) and the mana cost and Oracle text on card detail (`.typeBody`). The search filter's colour toggles show the letters W U B R G C. Collection rows, group detail, Quick Add, and Choose Printing show no mana cost.
- **Set symbols.** The catalog's `sets` table holds 1,070 sets, each with `icon_svg_uri` on `https://svgs.scryfall.io/sets/<code>.svg?<version>`, 369 distinct files. The phone shows set codes as text.
- **The web.** `src/frontend/src/shared/cards/ManaSymbols.vue` loads each symbol's `svg_uri` as an `<img>`, falling back to a text capsule; `SetBadge.vue` shows the set's SVG at 70% of a 2rem box on `--set-badge-bg` with a border, decorative, falling back to the code.
- **Why not fetch at run time.** iOS has no public API that draws an SVG downloaded at run time; that needs a third-party library, which AGENTS.md reserves for a design decision. Xcode's asset catalog compiles SVG files into vector images at build time ("Preserve Vector Data"), so bundling the files keeps the phone offline and dependency-free.
- **Print rows.** `CardDetailView.PrintRowView` shows `{SET} #{number}`, set name, release date, prices, owned count, and Add One, in a `VStack` (every row built at once). `ChoosePrintingSheet` lists the prints of up to 5 cards in a `List`. `EffectivePrint.imageURL(.small)` already gives Scryfall's 146×204 image. `CardImageCache` downloads only `https` on `cards.scryfall.io`, 4 at a time, capped at 300 MB.
- **The Xcode project** uses synchronized folders for `src/ios/Grimoire`, `GrimoireTests`, and `GrimoireUITests`, so new files there need no `project.pbxproj` edit. `Shared.xcconfig` turns off only the asset symbol extensions; this change also turns off asset symbol generation (`ASSETCATALOG_COMPILER_GENERATE_ASSET_SYMBOLS = NO`), because the app uses no generated asset symbols and Xcode's generated name for `SetIcons/all` is a disallowed symbol whose warning fails the build under `SWIFT_TREAT_WARNINGS_AS_ERRORS`.
- **Measured on 12/16/2026** (a throwaway download to a scratch folder, nothing committed): the 453 files total 893,623 bytes, the largest 20,327; every one passes the SVG Checks of Global Constraints. Xcode 27.2's `actool` compiles all 453. Compiled as served, the card symbols take 2.3 MB and the set symbols 40 MB, because set SVGs have no `width` or `height` and a 1,024-unit `viewBox`, so `actool` makes raster backups at 1,024 points; with a 32-point natural size (Decision 2) the set symbols take 2.2 MB and the card symbols 0.8 MB. Every one of the 453 served root elements has a valid four-number `viewBox` and neither `width` nor `height`. Four set files (`c21`, `iko`, `khc`, `znc`) make CoreSVG log an error, but each draws correctly when rendered and inspected.

## Goals / Non-Goals

**Goals:** real card and set symbols everywhere the phone draws one, through one layer; a print image in every print row of card detail and Choose Printing; no new dependency, no new network peer, no migration.

**Non-Goals:** symbols in collection rows and group detail (neither shows a mana cost today); set symbols and thumbnails in Quick Add's Other Prints list and in collection rows, which show `{SET} #{number}` and stay text (the owner's answers named card detail's print list and Choose Printing only); rarity colouring of set symbols (the web has none); the web app; change 5's scan screens (they can use the layer when they build).

## Decisions

### Decision 1: The symbol images are committed (owner, 12/16/2026)

Scryfall's SVGs, named by the seed bundle, are committed under `src/ios/Grimoire/Resources/Symbols.xcassets`, like the committed seed bundle. Builds need no network. The README's Data And Trademarks section and the About screen say where they come from. Alternatives the owner declined: downloading at build time into the Git-ignored `src/ios/Build/` (a fresh machine needs Scryfall before its first build) and the open-source Mana font (looks different from the web, and is a new third-party asset).

### Decision 2: `pnpm ios:symbols` writes the images and the lock

`scripts/ios/symbol-images.mjs`:

- **Reads** `src/catalog-seed/mtg/symbology_seed.json` (each entry's `svg_uri`) and `src/catalog-seed/mtg/sets_seed.json` (each set's `icon_svg_uri`). The image name is the URL path's last segment without `.svg` (Global Constraints, "Image Names"). Sets that share a file share one image. A URL that is not `https` on `svgs.scryfall.io` with path `/card-symbols/<stem>.svg` or `/sets/<stem>.svg` fails the run, naming it.
- **Downloads** one file at a time, each request starting at least 100 ms after the previous one, with `User-Agent: Grimoire-Scripts/1.0` and `Accept: image/svg+xml`, a 30-second timeout, `redirect: 'error'`, and no retry. A file whose lock entry has the same source URL and whose committed bytes match the lock's SHA-256 is reused without a request; `--force` downloads every file.
- **Checks** each body as served (Global Constraints, "SVG Checks") and fails the run, naming the file, when one fails.
- **Sizes** each file: it inserts `width` and `height` into the root `<svg>` element so the image's natural size fits 32 by 32 points at the `viewBox`'s proportions (Global Constraints, "Natural Size"). Nothing else in the file changes. Without this, `actool`'s raster backups of the set symbols take 40 MB (Context).
- **Writes** nothing into the repository until every file is downloaded, checked, and sized. Before any request it fails, naming the item, when the asset catalog's root holds anything besides `Contents.json`, `CardSymbols`, and `SetIcons` (`.DS_Store` aside), because a run replaces only those and a stray item would make every later run rewrite the catalog. It deletes the leftover folders under `src/ios/Build/symbol-images-staging/` (Git-ignored, outside the synchronized `Grimoire` folder, on the same volume) whose process is gone, builds the new `CardSymbols` and `SetIcons` folders in its own `<pid>` folder there, writes the lock to `symbol-images.lock.json.partial`, renames each old folder into its staging folder, renames each new one into place, renames the lock into place last, and deletes its staging folder, so a failed run leaves the committed images and lock as they were and an image the seed no longer names is removed. Output is byte-identical for the same inputs: sorted names, fixed JSON formatting, and the sized SVG bytes.
- **A file that fails** any check, sizing, or `actool` in a later run stops that run, and the change (or the seed refresh that caused it) goes back to the owner; there is no way to leave a named image out. Every file passes today (Context).
- **`--check`** downloads nothing and exits non-zero, naming each difference, when the committed images, the lock, and the seed disagree. For each image whose bytes match the lock, it also takes off the ` width="…" height="…"` the script inserted after `<svg` and requires that the result passes the SVG Checks, sizes back to the committed bytes, and has the lock's `source_sha256`, so a file changed together with its lock entry's `sha256` is caught. The lock must equal the script's own formatting of its entries sorted by asset, and no asset may appear twice. The script test runs the same check over the real repository, so `pnpm test:scripts` (and so `pnpm validate` and CI) catches a seed refresh that was not followed by `pnpm ios:symbols`.

### Decision 3: One symbol layer (owner, 12/16/2026)

The rule that maps text to symbols is not a view, so it lives in `GrimoireData` (AGENTS.md: code that is not a view belongs in a package):

- `CatalogSymbolTable` holds each card symbol's English label and image name, and each set's image name, read from the bundled catalog by `CatalogSearch.symbolTable()` for each screen that draws symbols; nothing caches it. It splits text into words and symbols with today's rule (a brace pair whose text, braces included, is a listed symbol, matched exactly; anything else stays text) and builds the spoken text.
- The app's `Components/Symbols/` holds three views on it: `SymbolText` (text with symbols inline, replacing `ManaSymbolsText`), `SymbolImage` (one symbol alone), and `SetSymbol` (the set badge). `FlowLayout` moves unchanged to its own file.
- Every symbol drawn on the phone goes through these views: search rows, card detail's costs and text, the search filter's colour toggles, and the set symbols of print lists. Change 5 can use them for its answers.

The owner declined "fix only this pass" (swap the capsule inside `ManaSymbolsText`), which would leave the next screen to build its own.

### Decision 4: How symbols look

- **Inline.** A symbol's image is as tall as the text style's point size at the current Dynamic Type size (`UIFont.preferredFont(forTextStyle:compatibleWith:)` for the view's `dynamicTypeSize`), with its own aspect ratio (wide symbols such as `{1000000}` stay wide), vertically centred on its line by `FlowLayout`, `Spacing.hair` apart. `SymbolText` takes the text style (`.body` on card detail, `.subheadline` in search rows, matching `.typeBody` and `.typeSmall`).
- **Fallback.** A listed symbol whose image is not in the bundle shows today's capsule. Unlisted brace text stays as written (`{w}` shows `{w}`), as today.
- **Accessibility.** The whole text is one element read with each symbol's English label, adjacent symbols apart by commas, exactly as `ManaSymbolsText.spokenText` does today.
- **Colours.** Card symbols keep Scryfall's own colours in light and dark mode, as the web does (`"template-rendering-intent": "original"`), except a card symbol drawn only in dark colours (Global Constraints, "Card Symbol Colours"): it is a template image (`"template"`) that `SymbolImage` draws in `Color.grimoire.textStrong`, the colour of the old capsules' text, so it reads in both modes. Without this, the seven such symbols of today's seed (`{CHAOS}`, `{D}`, `{H}`, `{L}`, `{P}`, `{PW}`, `{TK}`, all black) reach at best 1.17:1 against the dark `bg` (whole-change review, 12/17/2026). The rule is computed by `pnpm ios:symbols` from each SVG, so a new dark-only symbol is handled when a seed refresh brings one. The web draws the same seven in black on its dark background; that is a follow-up outside this change.
- **Colour toggles.** Each toggle in the search filter's Colors section shows the symbol (`{W}`, `{U}`, `{B}`, `{R}`, `{G}`, `{C}`) in place of its letter; its accessibility label stays the colour name from `SearchFilterSheet.colorNames`.
- **Set symbols.** `SetSymbol` is a 32-point square (the web's 2rem `SetBadge`) on `Color.grimoire.setBadgeBg` with a 1-point `border` stroke and `Radius.sm`, holding the set's image at 70% of the box, template-rendered in `Color.grimoire.setBadgeText`, the web's `SetBadge` look. It is hidden from VoiceOver (the row's text names the set). Without an image it shows the upper-cased code in `.typeMicro`.

### Decision 5: Print thumbnails (owner, 12/16/2026)

- **Card detail.** Each print row starts with a thumbnail of the print's front face at `small` (146×204), 56 points wide at the card's 488:680 ratio, then the row's text, whose title line starts with the `SetSymbol`. The prints sit in a `LazyVStack`, so a row's thumbnail loads only when SwiftUI builds the row, which is when it nears the screen; rows far below it download nothing. Tapping the thumbnail opens `ImageViewer` with that print's `large` image and the title `{card name}, {SET} #{number}`. Its accessibility label is "Image of {SET} #{number}" with the button trait. At accessibility text sizes the thumbnail sits above the stacked text.
- **One viewer.** Card detail keeps one `fullScreenCover(item:)` whose item, `ViewedImage(url: URL?, title: String)`, is set by the top image (the representative print's `large` image, titled with the card name, as today) or by a thumbnail.
- **Choose Printing.** Today each row is one default-style `Button` that chooses the print. It becomes an `HStack` of two sibling borderless buttons, never nested: the thumbnail, which opens the enlarged viewer (the sheet's own `fullScreenCover(item:)`), and the rest of the row (set symbol and today's text), which chooses as today. The sheet loads the symbol table once in its own `.task {}`, apart from its search `task(id: text)`.
- **Size.** `small`, about 10–15 KB per print (the owner declined `normal`, about six times the data).
- **Placeholder.** `CardImageView` gains `style: .compact`: the rounded card-shaped placeholder with no text, hidden from VoiceOver. `.full` (the default) is today's placeholder with the name. Thumbnails use `.compact`; card detail's top image, group detail, and the enlarged viewer keep `.full`. This revises the "Card Image Cache" requirement's placeholder sentence for print-list thumbnails only.
- **The cache's other rules are unchanged:** the thumbnails are ordinary `CardImageCache` reads.

The owner declined "tap a row to swap the big image" and "both".

### Decision 6: Set symbols now (owner, 12/16/2026)

Set symbols ship in this change with the card symbols, by the same script and lock, shown in print rows and Choose Printing only.

### Decision 7: No events, no migration

The change records no new usage event: viewing a symbol or a thumbnail is not an action the event contract measures, and opening the enlarged viewer records nothing today. No `user.sqlite` change; no catalog schema change (the columns already exist).

### Decision 8: Build on one branch, after approval

The change lands on `main` in phase `planned`, is claimed with `pnpm change:claim add-ios-symbol-and-print-images` after the owner approves, and is built on `change/add-ios-symbol-and-print-images/a` in its own worktree, groups in order. Nothing in it waits on changes 4 or 5; their write sets share `package.json`, `README.md`, `docs/architecture.md`, and `docs/development/ios.md` with this one, all as shared, and change 5 (`add-ios-card-scanning`) also shares `src/ios/Config/Shared.xcconfig`; `scripts/naming/terms.json`, which `deck-builder-loop` also shares, is shared here in case task 2.4 needs it. `docs/development/development.md` (its seed refresh steps) is shared too, as it is by `add-collection-backup-format`, `add-ios-collection-portability`, and `clone-migrated-test-databases`. The re-claim 95d2464a on `main` moved `Shared.xcconfig` from owned to shared and added `development.md` (Build Record).

### Plan Approval

Approved by the Repository Owner on 12/16/2026 (see Owner Approval).

## Global Constraints

### Image Names

| Source URL | Asset | Example |
| --- | --- | --- |
| `https://svgs.scryfall.io/card-symbols/<stem>.svg` | `CardSymbols/<stem>` | `{W/U}` → `CardSymbols/WU`, `{½}` → `CardSymbols/HALF` |
| `https://svgs.scryfall.io/sets/<stem>.svg?<anything>` | `SetIcons/<stem>` | `m10` → `SetIcons/m10` |

`<stem>` is 1 to 32 of `A-Z`, `a-z`, `0-9`, `_`, `-`. Any other URL gives no image name (the app shows the fallback; the script fails). Swift and the script apply the same rule; `SymbolImagesTests` (task 5.4) proves the app finds every name the script wrote.

### Asset Catalog Layout

```
src/ios/Grimoire/Resources/Symbols.xcassets/
  Contents.json                                  {"info":{"author":"xcode","version":1}}
  CardSymbols/Contents.json                      {"info":{"author":"xcode","version":1},"properties":{"provides-namespace":true}}
  CardSymbols/<stem>.imageset/<stem>.svg
  CardSymbols/<stem>.imageset/Contents.json      {"images":[{"filename":"<stem>.svg","idiom":"universal"}],"info":{"author":"xcode","version":1},"properties":{"preserves-vector-representation":true,"template-rendering-intent":"original"}}
                                                 ("template" when the SVG is single dark, Card Symbol Colours)
  SetIcons/Contents.json                         (as CardSymbols)
  SetIcons/<stem>.imageset/<stem>.svg
  SetIcons/<stem>.imageset/Contents.json         (as above, with "template-rendering-intent":"template")
```

JSON is written with two-space indentation, keys in the order shown, and a final newline.

### Card Symbol Colours

A card symbol's SVG is single dark when it names at least one colour, and every colour it names is dark. The colours are the values of its `fill` and `stroke` attributes and of the `fill` and `stroke` declarations in its `style` attributes and `<style>` elements, trimmed, lower-cased, without `!important`, leaving out `none`. A colour is dark when it is `#rgb`, `#rrggbb`, or `black` and its WCAG relative luminance is below 0.2; any other value (`url(#…)`, `currentColor`, `rgb(…)`, another name) is not dark, so the symbol keeps its colours. Over today's 84 card symbols the rule gives exactly `CHAOS`, `D`, `H`, `L`, `P`, `PW`, and `TK` (each drawn only in `#000` or `#111212`); `E`, black with a white mark, is not single dark. An SVG with no colour at all is not single dark although it draws in SVG's default black; none of today's does, and `SymbolImagesTests`' dark-mode contrast check would catch one.

### Natural Size

For a root `viewBox` of width `vw` and height `vh` (both positive), the script inserts ` width="W" height="H"` immediately after `<svg`, where `W = 32 × vw / max(vw, vh)` and `H = 32 × vh / max(vw, vh)`, each rounded to 3 decimals with trailing zeros and a trailing `.` removed (`32`, `17.143`). A root element that already has a `width` or `height` attribute, or a `viewBox` that is not four numbers with positive width and height, fails the run.

### Lock File, `src/ios/Config/symbol-images.lock.json`

```json
{
  "version": 1,
  "seed": {"symbology_seed.json": "<sha256>", "sets_seed.json": "<sha256>"},
  "images": [
    {"asset": "CardSymbols/W", "source": "https://svgs.scryfall.io/card-symbols/W.svg", "source_sha256": "<hex>", "sha256": "<hex>", "bytes": 590}
  ]
}
```

`source_sha256` is of the bytes as served; `sha256` and `bytes` are of the committed, sized file. `images` sorted by `asset` in code-point order. For sets sharing one file, `source` is the first such set's URL in code-point order of set code. The script reuses a file without a request when its lock entry's `source` equals the seed's URL and the committed file's SHA-256 equals `sha256`.

### SVG Checks

A body as served passes when it is at most 65,536 bytes (the script stops reading a body once it passes that), is UTF-8, its first element (after an optional XML declaration and whitespace) is `<svg` with a `viewBox`, and, with numeric character references (`&#…;`, `&#x…;`) decoded and case ignored, it contains none of `<script`, `<foreignObject`, `<image`, `<feImage`, `<use`, or `@import`, no `href` followed by optional whitespace and `=`, no `url(` other than `url(#…)` (an optional quote before the `#`), no event attribute (`on…=`) on any element, the root included, no prefixed element tag (`<` then a name and `:`, such as `<x:iframe`, matched by `/<[a-z_][\w.-]*:/`), no backslash (a CSS escape can spell a word the other checks look for), no `image-set(`, and no `<animate` or `<set` (either can set an attribute after load).

### Counts For This Seed (2026-11-27 Bundle)

84 card symbol images, 369 set symbol images, 1,070 sets mapped.

### App Strings

| Where | String |
| --- | --- |
| Thumbnail accessibility label | `Image of {SET} #{number}` (the row's title) |
| Enlarged viewer title from a print row | `{card name}, {SET} #{number}` |
| Colour toggle accessibility label | `White`, `Blue`, `Black`, `Red`, `Green`, `Colorless` (unchanged, `SearchFilterSheet.colorNames`) |
| About, Scryfall notice | `Card data and prices, and the mana and set symbol images bundled in the app, come from [Scryfall](https://scryfall.com). Card images load from Scryfall when you view them. Grimoire is not produced by or endorsed by Scryfall.` |
| About, Wizards notice | `Magic: The Gathering card names, card text, mana symbols, set symbols, and other game content belong to Wizards of the Coast.` |

The non-endorsement sentence and the Fan Content Policy notice are unchanged, so `scripts/ios/about-notice.test.mjs`'s existing checks pass; task 6.1 adds one for the symbol sentence.

## Interfaces Consumed

- `CatalogSearch` (`GrimoireData/Search/CatalogSearch.swift`): its internal `catalog: CatalogStore` and `catalog.database.read`; the tables `symbols(symbol, english, svg_uri)` and `sets(code, icon_svg_uri)`.
- `EffectivePrint.imageURL(_:back:)` with `.small` and `.large`; `CardDetailModel.printTitle(_:)`.
- `CardImageView(url:placeholderName:)`, `ImageViewer(url:name:)`, `AppModel.catalogSearch`.
- Design tokens `Color.grimoire.setBadgeBg`, `.setBadgeText`, `.border`, `.surfaceSunken`, `.textStrong`; `Spacing.hair`, `Spacing.xxs`; `Radius.sm`, `Radius.card`.

## Interfaces Produced

### `GrimoireData`, `Symbols/`

```swift
public struct CardSymbol: Sendable, Equatable {
    public let symbol: String        // "{W/U}", braces included
    public let english: String       // the symbol list's English text
    public let imageName: String?    // "CardSymbols/WU", or nil when the URL fails Image Names
    public init(symbol: String, english: String, imageName: String?)
}

public enum SymbolSegment: Sendable, Equatable {
    case text(String)
    case symbol(CardSymbol)
}

public struct CatalogSymbolTable: Sendable, Equatable {
    public static let empty: CatalogSymbolTable
    public init(symbols: [CardSymbol], setImageNames: [String: String])   // set code, lower case → "SetIcons/m10"
    public func symbol(_ braced: String) -> CardSymbol?                  // exact match
    public func segments(_ text: String) -> [SymbolSegment]              // today's ManaSymbolsText.segments rule
    public static func spokenText(_ segments: [SymbolSegment]) -> String // today's spokenText rule
    public func setImageName(for setCode: String) -> String?             // matched lower-cased with TextCase.lower
}

public enum SymbolImageName {
    public static func cardSymbol(svgURI: String?) -> String?
    public static func setIcon(svgURI: String?) -> String?
}

extension CatalogSearch {
    public func symbolTable() async throws -> CatalogSymbolTable
}
```

`CatalogSearch.symbols()` stays as it is (its test is change 3's) but the app stops calling it.

### Script, `scripts/ios/symbol-images.mjs`

```js
// stagingDir defaults to src/ios/Build/symbol-images-staging; the tests pass a scratch
// folder under src/ios/Build, so they never touch the repository's staging folder.
export async function writeSymbolImages({ seedDir, assetDir, lockPath, fetch, sleep, force, stagingDir })
export function checkSymbolImages({ seedDir, assetDir, lockPath })  // one line per difference
export function sizeSvg(body)      // the sized Buffer, or an Error naming the check it fails
export function isSingleDark(body) // Card Symbol Colours
```

### App Target, `Components/`

```swift
/// How one symbol is drawn: its bundled image, or the capsule holding its text without braces.
enum SymbolRendering: Equatable { case image(String), capsule(String) }

struct SymbolText: View {
    init(_ text: String, table: CatalogSymbolTable, textStyle: UIFont.TextStyle = .body)
    /// How each symbol of `text` is drawn, in order.
    static func renderings(_ text: String, table: CatalogSymbolTable, bundle: Bundle = .main) -> [SymbolRendering]
}
struct SymbolImage: View {
    init(_ symbol: String, table: CatalogSymbolTable, textStyle: UIFont.TextStyle = .body)
    /// The text style's point size at `dynamicTypeSize`: the height of a symbol in that text.
    static func height(textStyle: UIFont.TextStyle, dynamicTypeSize: DynamicTypeSize) -> CGFloat
    /// `.image` when the symbol has an image name and `bundle` holds it, else `.capsule`.
    static func rendering(_ symbol: CardSymbol, bundle: Bundle = .main) -> SymbolRendering
    /// `Color.grimoire.textStrong`: the colour of a template (single dark) card symbol.
    static let templateTint: Color
}
struct SetSymbol: View {
    init(setCode: String, table: CatalogSymbolTable)
    /// The image name when `bundle` holds it; nil means the code fallback.
    static func imageName(setCode: String, table: CatalogSymbolTable, bundle: Bundle = .main) -> String?
}
struct FlowLayout: Layout { var spacing: CGFloat }          // moved unchanged
struct ViewedImage: Identifiable {  // in PrintThumbnail.swift
    let url: URL?; let title: String; var id: String  // id: url text + title
    /// The print's `large` image, titled `{card name}, {SET} #{number}`; card detail and Choose Printing use it.
    @MainActor static func print(_ print: EffectivePrint, cardName: String) -> ViewedImage
}
struct PrintThumbnail: View { init(print: EffectivePrint, title: String, onTap: (() -> Void)?) }
struct CardImageView: View {
    enum Style { case full, compact }
    init(url: URL?, placeholderName: String, style: Style = .full)
    /// The placeholder's text lines: `.full` the name, plus "Image not downloaded." when offline; `.compact` none.
    static func placeholderLines(style: Style, offline: Bool, name: String) -> [String]
}
```

`CatalogSearchModel.symbols` and `CardDetailModel.symbols` become `symbolTable: CatalogSymbolTable` (default `.empty`), loaded with `symbolTable()` where `symbols()` is loaded today. `SearchFilterSheet` reads it from the search view's `CatalogSearchModel` (`model.symbolTable`), so a sheet opened before the table loads draws the symbols once it arrives. `ChoosePrintingSheet` loads it once in its own `.task {}` from `appModel.catalogSearch`.

## Risks / Trade-offs

- **An SVG Xcode cannot compile, or draws wrongly.** Asset catalogs support a subset of SVG. All 453 compile today and four log a harmless CoreSVG error (Context). Task 2.5 builds the app with the committed images and looks at those four, and `SymbolImagesTests` draws every image into a bitmap and requires visible pixels. A later failure goes back to the owner (Decision 2).
- **The sized files differ from Scryfall's bytes** by two root attributes. The lock keeps both hashes, so the change is visible and checkable.
- **The public repository holds Wizards of the Coast symbol art.** The owner's call (Decision 1); the README and About say where it comes from and whose it is, under the Fan Content Policy the README already carries.
- **A seed refresh needs `pnpm ios:symbols`.** The script test fails until it runs, and the failure names the command.
- **App size** grows by the compiled images, measured at about 3 MB with the natural size (0.8 MB card symbols, 2.2 MB set symbols); the Build Record records the real figure.
- **`check:naming` scans SVG text** because `.svg` is not in `scripts/naming/terms.json`'s `dataExtensions`. Task 2.4 runs it over the committed images; if it reports a hit in Scryfall's path data, the task adds `.svg` to `dataExtensions` (a shared file).
- **Thumbnail data.** About 1 MB for a card with 70 prints, loaded only as rows are built, within the existing cap.

## Review Focus

- **Offline and no new peer.** No code path requests `svgs.scryfall.io` from the app; thumbnails go only through `CardImageCache`.
- **One layer.** No view draws a symbol or set symbol except through `SymbolText`, `SymbolImage`, or `SetSymbol`; `ManaSymbolsText` is gone.
- **Text behaviour unchanged** except the drawing: the segment and spoken-text rules and their tests carry over exactly.
- **The script** is deterministic, refuses other hosts and redirects, checks every SVG, writes nothing on failure, and its check covers the real repository.
- **Accessibility.** Spoken labels, the thumbnail's label and button trait, set symbols hidden, colour toggles still named by colour, layouts at accessibility sizes.
- **The write set** names every path the tasks touch.

## Open Questions

None. The owner answered all six on 12/16/2026.

## Owner Approval

Approved by the Repository Owner on 12/16/2026, on the plan page for this change, with no changes requested.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/16/2026) | Independent subagent plan reviewer | Six material, seven minor. Material: (M1) the blank thumbnail placeholder contradicted "Card Image Cache"; (M2) "print lists" also covered Quick Add's Other Prints, which no task touched; (M3) "Compare prints" and "Mana cost and rules text" had no proving test, and `LazyVStack` builds rows ahead of the screen; (M4) the view tests needed statics the interfaces did not list; (M5) a failing SVG could not be left out as Risks said; (M6) groups 2 and 7 under-tiered. Minor: the search fixture's exact symbol test; today's Choose Printing button style; the search `task(id:)`; two viewer covers; non-atomic folder replacement; `check:naming` over SVGs; badge size, colour toggle names, a new test case called carried over, and no test for the About sentence | All applied. A scratch download and `actool` compile measured the files (Context), which also found the 40 MB set-symbol backups, fixed by the natural size (Decision 2, Global Constraints). (M1) MODIFIED "Card Image Cache"; (M2) the spec names card detail and Choose Printing, Non-Goals exclude Quick Add on purpose; (M3) the scenario says "far below", task 5.6 counts requests, task 5.5 opens Prodigal Pyromancer (`{2}{R}`, `{T}`); (M4) `SymbolImage.height`, `.rendering`, `SetSymbol.imageName`, `CardImageView.placeholderLines`; (M5) any failure goes back to the owner, no exclusion list; (M6) groups 2 and 7 T3. Minors: fixture rows gain URLs without new rows; sibling borderless buttons; a separate `.task {}`; one `ViewedImage` cover; staged folders renamed into place, lock last; task 2.4 runs `check:naming`; 32-point badge; toggles show the symbol in place of the letter; task 3.2 names the new case; task 6.1 extends `about-notice.test.mjs` |
| Plan 2 (12/16/2026) | Same reviewer | Two material, eight minor. Material: (1) group 7 still said T2 in its heading and task 7.1; (2) the Natural Size rule was not shown to hold for the 84 card symbols. Minor: staging beside the synchronized asset catalog; the hosted test's setup (refresh traffic, stores, environment, waits, scrolling, wording); no file for `ViewedImage`; the spec still said Scryfall's SVGs unaltered; the offline placeholder string missing from the requirement; the proposal's "rules unchanged"; `terms.json` missing from Decision 8; an unclosed parenthesis | All applied. (1) Group 7 T3 throughout. (2) Checked all 453 served roots (Context: valid `viewBox`, no `width` or `height`) and measured the sized card symbols at 0.8 MB; Risks says about 3 MB. Staging in `src/ios/Build/symbol-images-staging/`; task 5.6 rewritten; `ViewedImage` in `PrintThumbnail.swift`; spec names the added natural size and both hashes, and the offline placeholder sentence; proposal says download and storage rules; Decision 8 names `terms.json` |
| Plan 3 (12/16/2026) | Same reviewer, confirmation | None. Every round-2 fix verified. Minor (2): the design still said the about-notice test passes as is; a crash between the folder renames leaves the committed images missing until restored from Git | Both applied: the App Strings note names task 6.1's new check; task 6.3's docs say to run `git restore src/ios/Grimoire/Resources/Symbols.xcassets` after such a crash. **Closed: no further material findings** |
| Group 2 (12/17/2026) | Independent subagent, Full Layered Pass at T3 as the group's single reviewer | None. Minor (5): SVG checks could be bypassed (`href =`, `<feImage`, remote `url(`, entity-encoded references, root `onload`), with the cap checked only after buffering; two runs could collide on one staging folder; a failed lock write left new images beside the old lock; `git restore` alone leaves untracked image sets after a killed run; weak tests (cap boundary, partial-rename rollback, timeout value, height-only root, card-symbol query). Verdict: human approval required (a network script replacing committed folders, a CI-gating check, `Shared.xcconfig`) | Four fixed in 78a6d398 (SVG Checks amended), the docs point carried to task 6.3; confirmation pass: **no further material findings**. Before this review the orchestrator turned off asset symbol generation (`SetIcons/all` is not a valid Swift symbol) and widened the claim on `main` (d997ac99) |
| Group 3 (12/17/2026) | Independent subagent, T2 pass, single reviewer | None. Minor (2): `CardSymbol`'s public `init` missing from Interfaces Produced; no non-ASCII set-code test. The simulator's "vnode unlinked" log lines predate this change (fixture property order) | Both folded into dca095c1. **No further material findings** |
| Group 4 (12/17/2026) | Independent subagent, T1 Single Layered Pass | None. Nits (2): the U+A7CE test leaned on `lowercased()`; `SearchFilterSheet` took the table as a parameter and could keep an empty one | Both folded into b2a3bcd8. **No further material findings** |
| Group 5 (12/17/2026) | Independent subagent, T1 Single Layered Pass | None. Minor (3): a thumbnail stayed tappable during a save; no test that a thumbnail tap does not choose; the empty-label check only partly proves set symbols are hidden | First two folded into c52a4fda; the third accepted as is (the code hides the badge as one ignored element). **No further material findings** |
| Group 6 | Covered by the whole-change T3 review (task 7.1) | | |
| Whole change 1 (12/17/2026) | Six independent subagents, Full Layered Pass at T3, each in its own scratch worktree at ba9a5c90 (script and CI; symbol layer; thumbnails; accessibility and tests; spec, docs, and governance, which also reviewed group 6; build settings and runtime), then one batched verifier | Three material, all confirmed by the verifier: (M1) seven card symbols drawn only in black (`{CHAOS}`, `{D}`, `{H}`, `{L}`, `{P}`, `{PW}`, `{TK}`) almost disappear on the dark background, 1.05 to 1.28:1 (the verifier refuted `{E}`, which has white parts); (M2) the claim owned `Shared.xcconfig`, which change 5 shares, so change 5 could not be claimed while this change builds; (M3) the "Third-Party Data Notice And Security Policy" requirement did not name the committed symbol images. Minor (about 20, deduplicated in the fix list): the CI check did not re-verify committed bytes; more SVG check bypasses; a stray root item looped every run; tests used the real staging folder; the Windows-reserved `con` name; "read once" wording; braces on colour toggles before the table loads; README wording; spec wording for colour toggles; Choose Printing tap strips and accessibility layout; weak tests (laziness bound, decoded-image memory, toggle labels, large image, image path); the seed-refresh guide | All three material and every minor applied as the orchestrator decided (Build Record, "Whole-change review fixes, round 1"): the re-claim 95d2464a on `main`, then a0c6bc4f, 01cf88fa, ef601571, 410bb086, 444f90aa, 149abfa3. `con` accepted with a docs note. Not fixed here: the web shows the same black symbols in dark mode, a follow-up outside this change |
| Whole change 2 (12/17/2026) | Independent subagent, confirmation pass over `ba9a5c90..149abfa3` | None. Every fix verified; the four deviations (B2's sharing list, B11's `.accessibilityRepresentation`, B7's insets, the contrast test's compositing) justified. Minor (2): `docs/architecture.md` still said every symbol is read as its English text; an empty stray folder failed a run while `--check` passed | Both fixed in the closing commit: the architecture line names the colour toggles, and `checkSymbolImages` reports a stray root item that holds no file (test seen failing first). The verification `openspec-verify-change` asks for (every task done, each requirement and scenario met by the code, the design followed) was covered by the spec-and-docs reviewer and this pass. **Closed: no further material findings.** Verdict: human approval required, for a network script that replaces committed folders, a CI-gating check, `Shared.xcconfig`, and 453 committed third-party SVGs; the owner's approval to merge covers it (task 7.3) |

## Build Record

The builder records here: the script's first run (files, bytes, duration), the app size before and after, each group's test counts, and the acceptance results.

- **First `pnpm ios:symbols` run (12/17/2026, task 2.4).** 453 images written (84 card symbols, 369 set symbols, 1,070 sets mapped), 909 files under `Symbols.xcassets` (453 SVGs, 453 image-set `Contents.json`, 3 catalog and namespace `Contents.json`), 904,845 bytes of sized SVGs; 453 downloaded, 0 reused, in 72.9 s. A second run made no request and reported the images up to date. `pnpm check:naming` over the output: no hits, so `scripts/naming/terms.json` is unchanged.
- **Builder's correction (12/17/2026, task 2.5).** The first `pnpm ios:test` with the images failed to compile: Xcode's generated asset symbols hold a `#warning` that the name for `SetIcons/all` (Alliances) is a disallowed symbol, and `SWIFT_TREAT_WARNINGS_AS_ERRORS = YES` makes it an error. The Context said `Shared.xcconfig` already turned asset symbol generation off; it turned off only the extensions. This change adds `ASSETCATALOG_COMPILER_GENERATE_ASSET_SYMBOLS = NO` beside that line (write set widened on `main`, d997ac99) and the Context now says so. No requirement changes: the design intended generation off, and the app uses no generated asset symbols.
- **App build with the images (12/17/2026, task 2.5).** `pnpm ios:test` passed: 576 tests, 0 failed (as before the images). `actool` compiled all 453 images and printed no warning or error other than one "CoreSVG has logged an error" line, the expected CoreSVG errors of the Context. A temporary debug view (never committed) showed `c21`, `iko`, `khc`, and `znc` in the iPhone 17 simulator at 96 points, template-tinted, and at their 32-point natural size, light and dark; all four draw whole and correctly, as do the card symbols checked beside them. App size, `pnpm ios:test` Debug simulator build, test plug-in excluded: 96,194,132 bytes before, 97,986,884 after (+1,792,752); `Assets.car` 827,592 before, 2,666,568 after.
- **Builder's tightening (12/17/2026, group 2 review minors).** Global Constraints' SVG Checks now decode numeric character references before scanning and also reject `href` with whitespace before `=`, `<feImage`, any `url(` that is not a local `#` reference, and `on…=` event attributes; the script stops reading a body past 65,536 bytes. Staging moved to `src/ios/Build/symbol-images-staging/<pid>`, removing only folders whose process is gone, as `build-catalog.mjs` does, and the lock is written to `symbol-images.lock.json.partial` before the folder swap, so only a rename follows it. No requirement changes. All 453 committed images pass the tightened checks and size to the same bytes; `pnpm ios:symbols --check` reports them up to date, with no network run.
- **Symbol table in `GrimoireData` (12/17/2026, group 3).** `SymbolImageName`, `CardSymbol`, `SymbolSegment`, `CatalogSymbolTable`, and `CatalogSearch.symbolTable()` added under `GrimoireData/Symbols/`, each test-first (seen failing to compile, then passing). The search fixture's `{R}` and `{G}` rows and its `m10` and `qxa` sets gain links, `tkx` an `http` icon link, with no new rows; `SearchOptionsTests` passes unchanged. `SymbolImageNameTests`' cases were also run through the script's `cardSymbolImageName` and `setIconImageName`, which agree on every one. `pnpm ios:test` passed: 591 tests, 0 failed (576 before); `GrimoireDataTests` 245 tests in 25 suites (230 before), of which `SymbolImageNameTests` 4, `CatalogSymbolTableTests` 10, `CatalogSymbolsReadTests` 1. `CardSymbol` gains a public memberwise `init(symbol:english:imageName:)`, which the design's public `CatalogSymbolTable.init(symbols:setImageNames:)` needs for any caller outside the package.
- **Symbol views and their use (12/17/2026, group 4, tasks 4.1 to 4.5).** `FlowLayout` moved byte for byte to `Components/FlowLayout.swift`; `SymbolText`, `SymbolImage` (with `SymbolRendering`), and `SetSymbol` added under `Components/Symbols/`, test-first (`SymbolViewsTests` seen failing to compile, then passing). Search rows (`.subheadline`) and card detail's mana cost and Oracle text (`.body`) draw through `SymbolText`; `CatalogSearchModel` and `CardDetailModel` load `symbolTable` where they loaded `symbols` (their tests updated first and seen failing). The colour toggles show `SymbolImage` and keep their colour-name labels; `SearchFilterSheet` takes the table as `init(model:symbolTable:)`, a parameter the design names only in prose. `ManaSymbolsText.swift` and its tests are deleted, and four comments that named it are reworded, so `grep -rn "ManaSymbolsText" src/ios` finds nothing. A symbol given to `SymbolImage` that the table does not list shows as written (`{W}`), as in text. Group 3 review minors: the design's `CardSymbol` block lists its public `init`, and `CatalogSymbolTableTests` adds the set code `\u{A7CE}x1`, which the case table keeps and Swift's `lowercased()` maps to U+A7CF (seen failing with `lowercased()` in the lookup). `pnpm ios:test` passed: 593 tests, 0 failed (591 before); app `GrimoireTests` 167 tests in 19 suites (165 before: `ManaSymbolsTextTests`' 5 removed, `SymbolViewsTests`' 7 added); `GrimoireDataTests` 245 in 25 suites. Task 4.6's simulator screenshots (taken by the orchestrator on the iPhone 17 simulator, light mode, from the group 4 build; kept outside the repository): a search for "bolt" shows each row's mana cost as symbol images (Bolt Bend `{3}{R}`, Bolt of Keranos `{1}{R}{R}`), and "lightning bolt" shows Emeritus of Conflict // Lightning Bolt's two faces' costs split by `//`; Lightning Bolt's detail shows its `{R}` cost as the red symbol image; Prodigal Pyromancer's detail shows `{2}{R}` and the tap symbol image at the start of its Oracle text, inline with the text.
- **Group 4 review minors (12/17/2026).** `SearchFilterSheet` drops its `symbolTable:` parameter (now `init(model:)`) and reads `model.symbolTable`, so a sheet opened before the table loads updates when it arrives; Interfaces Produced says so. `CatalogSymbolTableTests` asserts `TextCase.lower` leaves U+A7CE as is, and keeps the `lowercased()` difference as a tripwire whose message says the case table may have been regenerated.
- **Print thumbnails and set symbols (12/17/2026, group 5, tasks 5.1 to 5.6).** `CardImageView` gains `Style` and `placeholderLines(style:offline:name:)`; `.compact` draws the card-shaped placeholder with no text, hidden from VoiceOver. `PrintThumbnail` and `ViewedImage` are in `Components/PrintThumbnail.swift`. Card detail's print rows start with the thumbnail and put `SetSymbol` before the title, in a `LazyVStack`; one `fullScreenCover(item:)` over `ViewedImage` serves the top image (titled with the card name) and each thumbnail (`{card name}, {SET} #{number}`, `large`). `PrintRowView` takes the thumbnail's action as a new `viewImage` closure. Choose Printing's rows are an `HStack` of two sibling borderless buttons, the thumbnail opening the sheet's own viewer and the set symbol and text choosing as before, with the table loaded once in its own `.task {}`. Test-first: `CardImageViewTests`' two new cases were seen failing to compile; `PrintThumbnailLoadingTests` was seen failing against the old print list (one `normal` request, and no rise after scrolling to the end); `SymbolsAndPrintsTests`' thumbnail and Choose Printing cases were seen failing (no thumbnail). `SymbolImagesTests` passed on its first run because group 2's images were already bundled; its third case shows the check fails for a missing name and for a clear image. Builder's correction: task 5.5's UI test found `SetSymbol`'s image still labelled with its asset name (`SetIcons/tsr`) under the badge's `accessibilityHidden(true)`; the badge now draws `Image(decorative:)` and hides the image, the code fallback, and itself as one ignored element. UI tests still list views hidden from VoiceOver, without a label, so the test checks that every image in the print row has an empty label and that nothing reads the set code or an image name, rather than that the row holds no image. The hosted test waits for a first image request before its 1-second settle, so a slow catalog open does not settle at zero. `pnpm ios:test` passed: 602 tests, 0 failed (593 before); app `GrimoireTests` 173 tests in 21 suites (167 in 19 before: `CardImageViewTests` +2, `SymbolImagesTests` 3, `PrintThumbnailLoadingTests` 1); UI tests 19 (16 before: `SymbolsAndPrintsTests` 3); `GrimoireDataTests` 245 in 25 suites. Task 5.7's screenshots (taken by the orchestrator on the iPhone 17 simulator, light mode, from the group 5 build, online; kept outside the repository): Lightning Bolt's print list shows each row's `small` thumbnail and set symbol (SLZ, SLD, MSC) before `{SET} #{number}`; tapping SLZ #63's thumbnail opened the viewer titled "Lightning Bolt, SLZ #63" with the `large` image, and Done closed it; Add One on that row added the copy; Choose Printing for that group shows the same thumbnail and set symbol (SLC, PLST, FDC, SLZ) in each row.
- **Group 5 review minors (12/17/2026).** Choose Printing puts `.disabled(saving)` on each row's `HStack` rather than on the choose button alone, so while a save runs a thumbnail cannot open the viewer and the sheet's dismissal cannot land under an open viewer. `SymbolsAndPrintsTests.testTappingAChoosePrintingRowsTextChoosesThePrint` first taps the chosen row's thumbnail, sees the viewer titled `Lightning Bolt, {SET} #{number}` open, taps Done, and sees the Choose Printing bar still there, so the thumbnail chose nothing; then it taps the row's text as before (the run tapped `Image of SLC #83`).
- **About notices (12/17/2026, task 6.1).** `about-notice.test.mjs` gains a case that the app's Scryfall notice says the mana and set symbol images bundled in the app come from Scryfall and the Wizards notice names set symbols, seen failing against the old notices; `AboutNotice.swift` then holds the App Strings' two notices. `pnpm test:scripts` passed: 832 tests, 0 failed. `pnpm ios:test` passed with the minors and the new notices: 602 tests, 0 failed (app `GrimoireTests` 173 in 21 suites, UI tests 19, `GrimoireDataTests` 245 in 25 suites, and the other package targets as before).
- **Documents (12/17/2026, tasks 6.2 to 6.5).** README's Data And Trademarks lists `Symbols.xcassets` and its lock as Scryfall data, adds set symbols to the Wizards line, and says the app bundles the mana and set symbol images. The iOS guide gains a "Symbol Images" section, checked against `symbol-images.mjs` as built: what the script reads, downloads, checks, sizes, and writes; reuse and `--force`; `--check` and its messages; exit codes; when to run it, and that `pnpm test:scripts` fails after a seed refresh until it runs; the staging folder and `symbol-images.lock.json.partial`; and recovery from a run killed between its renames, by running `pnpm ios:symbols` again or by `git restore` plus `git clean -fd` on the asset catalog, because `git restore` alone leaves the killed run's untracked new image sets, which `--check` reports. It also says why `Shared.xcconfig` sets `ASSETCATALOG_COMPILER_GENERATE_ASSET_SYMBOLS = NO` (names such as `SetIcons/all` are not valid Swift names, and the generated warning fails the build) and that the app uses no generated asset symbols. Its Where Things Live rows name `Components/Symbols/`, `PrintThumbnail`, `Symbols.xcassets`, the lock, the staging folder, and the script. The guide had no image sizes line, so the card images sentence of Catalog Refresh And Card Images now names `normal`, `small` in print rows, and `large`. The architecture overview's iPhone App gains a Symbols bullet (bundled vector images drawn by one layer), its Card images bullet names `small` thumbnails in the print rows of card detail and Choose Printing and their blank placeholder, and the `GrimoireData` row names the symbol table. `pnpm run check:docs`, `pnpm run check:openspec` (15 passed), `pnpm check:naming` (no hits), and `pnpm test:scripts` (832 tests, 0 failed) passed. The documents change no code, so the `pnpm ios:test` run recorded under task 6.1, made with these edits in the tree, stands for them.
- **Whole-change review fixes, round 1 (12/17/2026).** `main` (with re-claim 95d2464a) was merged into the branch first. (M1) Dark-only card symbols: `SymbolImagesTests.everyCardSymbolStandsOutInDarkMode` draws every symbol of the bundled list through `SymbolImage` in dark mode with `ImageRenderer` at 3×, lays each pixel over the dark `bg`, and requires one to reach 3:1; it was seen failing on the committed images for exactly `{CHAOS}`, `{D}`, `{H}`, `{L}`, `{P}`, `{PW}`, and `{TK}` (best 1.17:1; `{H}`, in `#111212`, 1.05:1). Each pixel is laid over the background rather than required to be fully opaque, because `{C/W}`'s group `opacity` of .963 leaves it no fully opaque pixel. The script's `isSingleDark` (Global Constraints, "Card Symbol Colours") and its tests (the `dark-only.svg` and `light-fill.svg` fixtures, style declarations, `none`, unread colours, the 0.2 threshold, and a check case for a dark-only symbol left `original`) were seen failing first; over the 84 committed card symbols the rule gives exactly those seven. `pnpm ios:symbols` was then run with `fetch` replaced by one that throws: 0 downloaded, 453 reused, and only those seven `Contents.json` files changed, to `template`; the SVGs and the lock are unchanged. `SymbolImage` draws its image with `.foregroundStyle(SymbolImage.templateTint)` (`Color.grimoire.textStrong`), which a template image takes and an original one ignores; `SymbolViewsTests` checks the tint and that `CardSymbols/D` is a template image and `CardSymbols/R` is not. `pnpm ios:test` passed: 605 tests, 0 failed (app `GrimoireTests` 176 in 21 suites, 173 before; UI tests 19; `GrimoireDataTests` 245 in 25 suites). `pnpm test:scripts` passed: 838 tests, 0 failed. Script minors (r1-1 to r1-4, r5-4), each test-first, seen failing against the old script: `checkSymbolImages` now takes the inserted natural size off each image whose bytes match the lock and requires the SVG Checks, the same sized bytes, and the lock's `source_sha256` (Decision 2), and requires the lock sorted by asset with no asset twice; tests catch an SVG changed together with its `sha256` and `bytes`, one that fails the checks with both hashes forged, one with no natural size, an out-of-order lock, and a duplicate entry. The SVG Checks also reject a prefixed element tag, a backslash, `image-set(`, `<animate`, and `<set`, with one fixture each and a test of each message. A stray item in the asset catalog's root fails a run before any request, naming it (`.DS_Store` aside). `writeSymbolImages` takes `stagingDir` (Interfaces Produced, Script), and every test passes its own folder under `src/ios/Build/`, so `src/ios/Build/symbol-images-staging` is no longer touched by the tests. All 453 committed SVGs pass: `pnpm ios:symbols --check` reports them up to date, and taking off and re-adding the natural size with `sizeSvg` gives each one's committed bytes and its lock `source_sha256`. `pnpm test:scripts` passed: 851 tests, 0 failed. No file under `src/ios` changed, so the `pnpm ios:test` run above stands. (r6-1) `SetIcons/con.imageset` (Conflux) cannot be checked out on Windows, where `CON` is a reserved name; accepted without a rename, and the iOS guide's Symbol Images section says the repository is built on macOS and checked on Linux. Spec and documents (B1 to B5, B14): a `current-state-documentation` delta MODIFIES "Third-Party Data Notice And Security Policy" so its list of Scryfall data, and its scenario, name the app's symbol images in `Symbols.xcassets` and their lock, and the proposal lists the capability; the ios-application delta says a symbol in text is read as its English text and a colour choice keeps its colour name; the claim change is recorded: the re-claim 95d2464a on `main` moved `src/ios/Config/Shared.xcconfig` from owned to shared, because change 5 (`add-ios-card-scanning`) also names it, and added `docs/development/development.md` to shared, which Decision 8 now says; Decision 3 and `docs/architecture.md` say each screen that draws symbols reads the table from the catalog (nothing caches it); the README's iPhone sentence is split so the catalog is not read as built from the images; and the development guide's Regenerating The Seed Bundle says the same change runs `pnpm ios:symbols` and commits its output, linking the iOS guide's Symbol Images section. `pnpm exec openspec validate add-ios-symbol-and-print-images --strict` passed. App fixes (B6 to B8), each test-first in `SymbolsAndPrintsTests`, seen failing first: a Choose Printing row is a layout that switches as `PrintRowView`'s does, with the thumbnail above the choosing button at accessibility text sizes (the new accessibility-size case launched at `UICTContentSizeCategoryAccessibilityM` saw the text beside the thumbnail); the choosing button's label fills the row with `.frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)` and `.contentShape(Rectangle())`, the row's layout takes `.fixedSize(horizontal: false, vertical: true)` so the label takes the thumbnail's height, and `.listRowInsets` keeps only the leading inset, with the padding inside the label, so the choosing button spans the cell from the thumbnail to its trailing edge, top to bottom (seen failing with a 12-point gap after the thumbnail), and a tap near its bottom-right corner chooses. A colour toggle shows the bare letter while `model.symbolTable` does not list its symbol. The new Filters case (B11) found each toggle's symbol image listed as its own element read by its English text (`one white mana`, `one colorless mana`), and `.accessibilityHidden(true)` on the image left the label in place, so each toggle now carries `.accessibilityRepresentation` of a plain toggle named by the colour; the case then passed. `pnpm ios:test` passed: 607 tests, 0 failed (605 before); UI tests 21 (19 before: `SymbolsAndPrintsTests` 5); app `GrimoireTests` 176 in 21 suites; `GrimoireDataTests` 245 in 25 suites. Tests (B9 to B13): `PrintThumbnailLoadingTests` empties `DecodedImageMemory.shared` first, through a new `removeAll()` (`CardImageViewTests` checks it), so an image an earlier test decoded is requested again; its first count must be at most 20 (`firstScreenRequests`), with a message naming the count; and `CountingImageTransport` records every request's host, none of which is `svgs.scryfall.io`. `ViewedImage.print(_:cardName:)` builds the enlarged viewer's image for card detail and Choose Printing alike, and `CardDetailModelTests` checks its URL holds `/large/` and its title is `Ember Spark, TSB #7`. `SymbolText.renderings(_:table:bundle:)` gives what each symbol of a text draws, and `SymbolImagesTests` checks that `{2}{R}` and `{T}` give `.image` over the bundled catalog. The new statics were seen failing to compile first; the tightened bound and the host check passed on their first run, as the code already met them. `pnpm ios:test` passed: 610 tests, 0 failed (607 before); app `GrimoireTests` 179 in 21 suites (176 before: `CardImageViewTests`, `CardDetailModelTests`, and `SymbolImagesTests` +1 each); UI tests 21; `GrimoireDataTests` 245 in 25 suites. Orchestrator evidence: a simulator dark-mode check at ef601571, with screenshots taken by the orchestrator (kept outside the repository): Season of Gathering's `{P}` pawprints in card detail's Oracle text show tinted light on the dark background, and the set symbols in print rows show on their light badge.
- **Acceptance (12/17/2026, at 5ccecd58).** `pnpm ios:test` passed: 610 tests, 0 failed (app `GrimoireTests` 179 in 21 suites; UI tests 21; `GrimoireDataTests` 245 in 25 suites; the other packages 55, 108, 1, and 1). `pnpm test:scripts` passed: 852 tests, 0 failed. `pnpm check:naming`: no hits. `pnpm check:write-set`: 990 committed changed paths inside the declared set. `pnpm run check:openspec`: 15 passed, 0 failed. `pnpm run check:docs`: passed. `pnpm exec openspec validate add-ios-symbol-and-print-images --strict`: valid. `git diff --check main...HEAD`: clean. Earlier, at 149abfa3, the orchestrator looked at Choose Printing in dark mode on the simulator: each row shows its thumbnail, set symbol, number, set name, date, and finishes.
- **Phone check (12/17/2026, `main` at 84e788f7).** The owner installed the `main` build on an iPhone 15 Pro and checked it. Mana symbols show as images, black-only symbols are tinted light in dark mode, set symbols sit on a light badge, a print thumbnail opens the large image, and Lightning Bolt's long print list scrolls smoothly. The owner marked the thumbnail check as a problem: they saw no Choose Printing, and tapping a row anywhere but Add One did nothing. The check list had pointed at card detail's print list, where a row answers only to its thumbnail, Add One, and its context menu by design; Choose Printing opens from a collection group, through Edit's Printing button or, for a group without a catalog print, the group's own Choose Printing button. That row tap is proven by the UI test `testTappingAChoosePrintingRowsTextChoosesThePrint`, not on the phone. The owner's other notes (set symbols coloured by rarity, a modal image viewer with pinch-to-zoom, card detail layout, the font, card legality, and button labels) are new work, outside this change.
