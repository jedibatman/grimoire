## Context

The owner's phone check of 12/17/2026 asked for four things on card detail: a card-like header (name left, mana cost right), Oracle text in a container, legality, and a fix for Oracle text that sometimes overlaps the artist. The decisions page of 12/17/2026 added a fifth: tapping a print row shows that print. This change does those five and nothing else on the screen.

What exists today:

- **The header.** `CardDetailView.text(_:)` stacks the card name (`.typeHeading`, header trait), then per face: the face name when the card has more than one face (`.typeHeadline`), the mana cost (`SymbolText`, `.body`), the type line (`.typeSmall`, muted), and the Oracle text (`SymbolText`, `.body`); then the representative print's artist as a `Label` with `paintbrush.pointed`. Everything is left-aligned in one column on `Color.grimoire.bg`.
- **The layout behind symbol text.** `SymbolText` splits each line of text into words and symbols and lays them out with `FlowLayout` (`Components/FlowLayout.swift`), which search rows also use for their mana cost (`CatalogSearchView.swift:147`). `FlowLayout.sizeThatFits` arranges its rows at `proposal.width ?? .infinity` and reports the widest row's width and the rows' total height. `placeSubviews` arranges them again at `bounds.width`, and places each word at its exact fractional measured size. If a parent ever placed the layout in bounds a fraction of a point narrower than the widest row, that row's last word would wrap and the layout would draw one more row than the height it reported, over the artist. **This is a hypothesis, not a proven cause.** The plan reviewer ran the real `FlowLayout` on macOS inside card detail's nesting at 300 to 400 points in thirds of a point (4,212 placements, 12/17/2026): placement always equalled the reported size and the row count never changed. The owner did see the overlap on the phone, so the cause is real but not yet found; group 2 looks for it on the simulator before anything in the layout changes (Decision 3).
- **Word gaps.** `SymbolText.pieces` splits text after each space and keeps the space at the end of each word, and `FlowLayout(spacing: Spacing.hair)` adds 2 points more between every two pieces. A gap is about one and a half spaces: the reviewer measured "This creature deals 1 damage to any" at 287 points against 274 as one plain `Text`. The text reads as if justified, and the extra width wraps lines early (Prodigal Pyromancer's "target." wraps at 361 points). This is a proven defect (Decision 3).
- **Legality data.** The bundled catalog already holds every card's legality: `oracle_cards.legalities` is one letter per format (`L`, `N`, `R`, `B`) in the order of `catalog_info.legality_formats` (23 Scryfall formats in today's bundle, `alchemy` to `vintage`), which `CatalogStore` decodes into `CatalogCard.legalities: [String: Legality]` (`CatalogTypes.swift:52-56`, `CatalogStore.swift:251-262`). Nothing shows it. The catalog build refuses a status outside the four, so `Legality` has exactly four cases. The catalog's data date is `CatalogManifest.seed.sourceUpdatedAt` (`2026-11-27T10:06:22Z` today), which Settings shows as Card Data From and the refresh overlay compares against. Each print has `released_at` (`YYYY-MM-DD` or null), and `CatalogSearch.specialPrint` is the web's special-print rule in SQL (set type `art_series` or `memorabilia`, layout `art_series`, a set name containing "art series", or a blank token).
- **The web's Legality region** (`CatalogDetailView.vue:458-498`, `prints.ts:166-213`, `LegalityProductRule.cs:12-56`, `vue-frontend-application` Oracle detail route): 13 formats in a fixed order with fixed labels; a format the provider omits is `not_legal`; the statuses read Legal, Not legal, Restricted, Banned, upper-cased by CSS, colored `--success-text`, `--muted`, `--warning-text`, `--danger-text`. The region is absent when no family print (every print but special prints) is released; when the catalog data date's UTC day is on or before the earliest release date among released family prints it shows a notice in place of the list; otherwise the list and "Catalog data as of {date}.". A refresh on the web re-imports legality; on the phone legality changes only with a new bundled catalog, because the price refresh never touches it.
- **The representative print.** `CardDetailModel.representativePrintID` is a `let` from the route; `representativePrint` falls back to the search's representative, then the newest released print. It drives the top image, the artist, and Add To Collection. The web's print row is a link to that print's page, tagged "Shown" with `aria-current` when it is the page's print (`CatalogPrintRow.vue`).
- **Print rows.** `PrintRowView` is an `HStack` (a `VStack` at accessibility sizes) of the thumbnail button, a text column, a `Spacer`, and the owned count with the add button, with a context menu offering Add To Collection. The text column has no action, so a tap on it does nothing. UI tests find the row by its identifier `print {SET} #{number}` and read its title as a static text inside it (`SearchTests.swift:59`, `SymbolsAndPrintsTests.swift:74`).
- **Events.** `card_viewed` is recorded once when card detail opens (`CardDetailModel.open()`), with the print count; its table belongs to "Collection Usage Events".

## Goals / Non-Goals

**Goals:** a header that reads like a card; Oracle text set apart in a panel, with words spaced as plain text; the overlap the owner saw found and fixed, or guarded by a test and handed back to the owner's phone check when the simulator cannot show it; the web's legality, with its gating; a print row tap that shows that print.

**Non-Goals:** the add buttons' labels (`shorten-ios-add-labels`); the enlarged image viewer and how the top image or a thumbnail opens it (`improve-ios-image-viewer`); the font and rarity colors (the look-and-feel change); power, toughness, loyalty, keywords, or rulings on card detail; legality anywhere but card detail; a legality refresh (legality changes only with a new bundled catalog); search rows' look (they share the fixed layout and gain only the fix).

## Decisions

### Decision 1: A print row tap shows that print (owner, 12/17/2026)

The owner chose "Show That Print": on the same screen, the top image, artist, and Add To Collection switch to the tapped print. The web opens that print's page instead.

- **Model.** `CardDetailModel` keeps `representativePrintID` as the route gave it and gains `shownPrintID: UUID?` (observable, nil until a tap), `show(_:)`, `shownPrint` (the tapped print while the card lists it, else `representativePrint`), and `isShown(_:)`. The top image, its enlarged viewer, the artist, and the filled Add To Collection read `shownPrint`; `representativePrint` keeps its meaning, so its tests stand. The shown print survives `collectionChanged()` rereads; the catalog is read-only, so its print cannot vanish, but `shownPrint` falls back to the representative if it ever does.
- **The tap target.** The row's text column (set symbol, title, set name, release date, prices, and the Scryfall note) becomes a plain-style `Button` whose label fills the space beside the thumbnail and the owned count column (`.frame(maxWidth: .infinity, alignment: .leading)` and `.contentShape(Rectangle())`, replacing the `Spacer`), the pattern Choose Printing's rows use. That button is the tap target: the owned count, the add button, the thumbnail, and the gaps between them do not show the print, and the requirement says so. A whole-row background tap was weighed and declined: it would make a missed tap on the add button show a print instead. The thumbnail and the add button stay sibling buttons, never nested, so they keep their actions; the row's context menu stays on the whole row, so a long press still opens Add To Collection for that print.
- **Showing (owner, 12/17/2026).** A tap calls `model.show(print)`, and the tapped row stays where it is on the screen, so the reader stays where they are in the print list, and VoiceOver focus stays on the tapped row. The app posts the announcement "Showing {SET} #{number}." with `.accessibilitySpeechQueueAnnouncement` set, so it follows the row's own speech rather than cutting it off. The owner's answer: "show the printing, mark the row as activated or something, and the user stays where they are in the list.. scrolling to the top I can see being annoying." The row's activated look (below) is what tells a sighted reader the tap took; the top image, artist, and Add To Collection are already switched when they scroll back up. Tapping the row already shown changes nothing and announces nothing.
- **Marking: the activated row.** The shown row is marked two ways, both from existing tokens, as the web's `aria-current` row is (`CatalogPrintRow.vue`: `--surface-raised` behind, an `--accent` border): the whole row sits on `Color.grimoire.surfaceRaised` in a `RoundedRectangle(cornerRadius: Radius.md)` with a 1-point `Color.grimoire.accent` stroke; and its title line ends with a "Shown" tag, the web's `print-row-tag`: `.typeCaption` semibold, upper-cased, `Color.grimoire.muted`, `Spacing.hair` by `Spacing.xs` padding, a 1-point `Color.grimoire.controlBorder` border with `Radius.xs`. Every row gets `Spacing.xs` of inner padding, shown or not, and the tag keeps its place while hidden, so marking a row moves nothing; where the tag does not fit beside a long title, or at accessibility sizes, it goes on a line of its own only while shown. That, or an artist's name that wraps, can change the height of what is above the tapped row, so the screen scrolls by as much and the tapped row stays where it is (`RowHold`, for the half second in which the tap's changes settle, or until the reader scrolls). Its button has the `.isSelected` accessibility trait, the phone's `aria-current`. The button's label is its texts together, so VoiceOver reads "Shown" with the title, as the web's link name does; its hint is "Shows this print above.".
- **No event.** Showing a print records nothing. `card_viewed` means card detail opened, once per opening, with the card's print count; a print switch is not an opening, and recording it would count one visit many times. No new event either: nothing in the event contract measures print browsing, the owner asked for none, and adding one would need its own requirement and table. Showing a print queues no refresh (opening the card queued all its prints) and changes no copy.

Alternative declined: navigating to a print-only screen as the web does (the owner chose the same screen).

### Decision 2: Legality as the web shows it (owner, 12/17/2026)

The owner chose the web's 13 formats, order, labels, status words, colors, and release gating.

- **Where the rules live.** The format list, the status words, and the gating rule are not views, so they live in `GrimoireData/Legality/` (AGENTS.md): `CardLegality.formats` (13 `LegalityFormat`s, Global Constraints), `CardLegality.rows(_:)` (a row per format, a format the card's legalities lack reading `notLegal`, as the web's `LegalityProductRule.Rows`), `Legality.displayText`, and `CardLegality.state(firstRelease:catalogDataAsOf:)`, the web's `legalityState`.
- **The release read.** `CatalogSearch.firstGameplayRelease(oracleID:today:)` reads the earliest `released_at` among the card's prints that are not special (by `CatalogSearch.specialPrint`, the same SQL search uses) and are released by `today` (a non-null `released_at` on or before it, the web's `ReleaseStatusProductRule.IsReleased`); nil when there is none. A print with no date is not released, so a released print always has a date, unlike the web's case "a released print can arrive without a date"; that branch has no phone counterpart.
- **The state.** `releasePending` when there is no first release: the section is hidden. Otherwise, when the catalog data date (`seed.sourceUpdatedAt`) parses with `Timestamp.date(from:)` (exactly `YYYY-MM-DDTHH:MM:SSZ`, the form the catalog build writes; it takes no offset) and its UTC calendar date is on or before the first release (compared as `YYYY-MM-DD` text), `refreshPending(firstRelease:)`: the section shows its heading and the pending sentence in place of the list. Otherwise, including an unparseable date, `current`: the list and "Catalog data as of {date}." (no date line when the date does not parse).
- **The sentence.** The web says "A catalog refresh will update it."; the phone's refresh never updates legality, so the phone says "An app update with newer catalog data will show it." (Global Constraints, App Strings). Everything else matches the web's sentence.
- **Look.** A heading "Legality" (`.typeHeading`, header trait, as "Prints"), then a surface panel (Decision 4) holding one row per format: the label left (`.typeSmall` semibold, `Color.grimoire.text`) and the status right (`.typeCaption` bold, upper-cased with `.textCase(.uppercase)`, colored `successText` for Legal, `dangerText` for Banned, `warningText` for Restricted, `muted` for Not legal, the web's CSS). Rows are `Spacing.xs` apart vertically with a `Divider` between them. Each row is a `ViewThatFits(in: .horizontal)` of the side-by-side row (`Spacer(minLength: Spacing.md)` between) and a stacked one (status under label), so it works at accessibility sizes. VoiceOver reads each row as one element, "{Format}, {Status}" in the status's own case ("Modern, Legal"). Under the panel, "Catalog data as of {date}." in `.typeSmall` muted.
- **Order on the screen.** Image, header and text, Add To Collection, Legality, Prints. Legality goes before the print list because a card can have 80 prints.
- **Dates.** Both dates use card detail's medium en-US style in UTC (`Nov 27, 2026`), `CardDetailModel.dateStyle(timeZone:)`, as the release dates in print rows do.
- **Loading.** `CardDetailModel.load()` reads the first release with the catalog search it already uses for the symbol table, using `dayText(now())` as today, and sets `legality`. A failed read hides the section, as a missing catalog does.

### Decision 3: Find the overlap before changing the layout, and space words as plain text

**The overlap.** The owner saw Oracle text over the artist on the phone, and that report stands. What the plan does not know is the cause (Context), so no layout change ships on a guess:

1. **Reproduce first, on the simulator.** `CardTextOverflowTests` (a hosted app test, run before any other task of group 2) draws card detail's text block inside today's nesting, copied line for line from `CardDetailView`: a `ScrollView` holding a `VStack(alignment: .leading, spacing: Spacing.xl)` padded by `Padding.panel` on `Color.grimoire.bg`, holding the text `VStack(alignment: .leading, spacing: Spacing.md)` with the name, each face's `VStack(alignment: .leading, spacing: Spacing.xs)` of cost, type line, and Oracle `SymbolText`, and the artist `Label`. It hosts that in a `UIHostingController` in a `UIWindow` at the screen's scale, light appearance; records the Oracle text's and the artist's frames with `onGeometryChange` in the window's coordinate space; draws the window with `drawHierarchy(in:afterScreenUpdates: true)`; and requires that no pixel of the strip from 1 point below the Oracle text's bottom to 1 point above the artist's top, across the content's width, is darker than `Color.grimoire.border` (relative luminance below the border's), so the strip holds only background, panel, and border and no ink. An overflowing line, about 22 points tall, would put ink in that strip, which is 12 points tall today. Runs: window widths giving 300 to 400 points of content in steps of a third of a point at `.large`; and a 393-point window (an iPhone 15 Pro, 361 points of content) at every Dynamic Type size from `.xSmall` to `.accessibility5`. Cards, read from the bundled catalog: Baldur's Gate Wilderness (the longest Oracle text holding a symbol among cards search finds, 1,489 characters in the 2026-11-27 bundle), Greater Morphling (a long text dense with symbols, 639), and Prodigal Pyromancer (a short text that starts with a symbol and wraps near 361 points). The failure message names the card, width, text size, and first marked row.
Group 5 moves the header and text block into `CardTextSection` (Interfaces Produced), which `CardDetailView` uses, and points this test at it inside the same `ScrollView`, padding, and full-width clear line, with no artist, so that nothing but the panel lies below the Oracle text. For a single-faced card the text's reported bottom is the section's own bottom less `Padding.panel`, so the section needs no hook for the test. A second run with an artist requires the section to be taller by at least the artist's line. So from then on the guard draws the real code rather than a copy.
2. **If it fails,** the builder finds the mechanism (systematic debugging: log the proposal, the reported size, and the bounds at each placement) and records it in the Build Record. When it is the one the Context describes, `placeSubviews` arranges at `min(proposal.width ?? .infinity, bounds.width + 1)`, the width the parent offered, never more than a point past the bounds, instead of `bounds.width`; `FlowLayoutTests` then pins that contract as a regression test (placement in bounds a third of a point narrower than the reported width keeps the reported rows). It is not proof of the cause; the rendering test is. When the mechanism is another, the builder stops and reports it with a proposed fix to the orchestrator, which amends this decision before the fix.
   **Amended 12/22/2026 (orchestrator, from the group 2 review).** The test failed on the unchanged layout once its nesting held a full-width view, as the app's does, and the mechanism is a variant of the Context's: the bounds equal the reported width, and a rounding difference between two ways of adding a row's width drops its last word onto an uncounted row (Build Record, 2.2). The fix is one expression for both sums, and the placement width above. The test changes with it: its nesting has a full-width clear line; Emissary Green and Mirror Mockery, which failed, join its cards; the artist is laid out but not drawn, and a whole row of body text below the Oracle text must hold no ink, so an extra row shows at every text size.
3. **If it passes,** no overflow change goes into `FlowLayout`. The builder records the runs in the Build Record, the test stays as a guard, the panel and the word-gap fix below still ship, and the owner's phone check (task 7.3) asks the owner to open the card where they saw the overlap, at their text size, and say whether it still shows. A sighting there opens a follow-up change with that card as its reproduction.

**Word gaps.** Words keep their own trailing space and get no more. `FlowLayout`'s one `spacing` becomes a gap rule and a line spacing: `FlowLayout(gaps:lineSpacing:)`, where `gaps[i]` is the space between piece `i` and piece `i + 1` when they share a row, and nothing is added at a row's start or end (a gap at a wrap is dropped). `SymbolText` gives `Spacing.hair` between two pieces when either is a symbol and 0 between two words, and `lineSpacing: Spacing.hair`, as today. So `{2}{R}` is still its two symbol widths plus `Spacing.hair`, search rows' costs keep their look (a two-part cost's " // " is text, so it is 2 points narrower), a line that starts with a symbol starts at the margin, and a line with no symbol measures as plain text. Nothing is padded; `SymbolImage` is unchanged, and so are the color toggles. `SymbolTextSpacingTests`, failing first, requires `SymbolText` of a symbol-free line to fit within one pixel (`1 / displayScale` points) per word of the width of `Text` of the same line (each word is its own pixel-rounded `Text`) and `{2}{R}` to fit its symbols plus `Spacing.hair` within `1 / displayScale`. `gaps` is indexed by subview, so each piece of `SymbolText` must produce exactly one subview; a one-line comment in `SymbolText` says so.

The two `FlowLayout` statics, `size(of:gaps:proposal:lineSpacing:)` and `frames(of:gaps:proposal:bounds:lineSpacing:)` (Interfaces Produced), hold its arithmetic over measured sizes, so the tests can check the spacing and, if step 2 applies, the placement contract.

### Decision 4: One surface panel for Oracle text and Legality

The design system's panel (Visual Direction, Surfaces: flat, a 1-pixel `--border`, `--radius-lg`, a surface color) on the phone is `SurfacePanel`, a view modifier `.surfacePanel()`: `Padding.panel` padding (the guide's `--pad-panel`), full width with leading alignment, `Color.grimoire.surface` behind, and a 1-point `Color.grimoire.border` stroke on a `RoundedRectangle(cornerRadius: Radius.lg)`. Card detail's background is `Color.grimoire.bg`, so the panel stands apart in both appearances (light `#ffffff` on `#f7f4ee` with a `#d8d0c2` border; dark `#211e2a` on `#18161f`). Oracle text keeps `Color.grimoire.text`, whose contrast on `surface` the palette tests already hold. Each face with Oracle text gets its own panel, holding only that text; a face without Oracle text gets none. The face name row and type line stay outside, above it, and the artist stays below the last panel. Every value is a token, so the design system guide needs no new token.

### Decision 5: The header row

- **Single-faced cards.** One row: the card name (`.typeHeading`, header trait) on the left and the mana cost (`SymbolText` with `textStyle: .title2`, so its symbols are as tall as the name's text) on the right. A card with no mana cost, or a blank one, shows the name alone.
- **Multi-face cards.** The full name (`Fire // Ice`) stays the heading on its own; then each face has a row: the face name (`.typeHeadline`) left and that face's mana cost (`SymbolText`, `textStyle: .headline`) right, then the face's type line, then its Oracle text panel.
- **Fitting.** `CardNameRow` is a `ViewThatFits(in: .horizontal)` of an `HStack(alignment: .center)` with the name, `Spacer(minLength: Spacing.md)`, and the cost, and a `VStack(alignment: .leading, spacing: Spacing.xs)` with the cost under the name. `ViewThatFits` measures the name unwrapped, so the side-by-side row is used only when the whole name fits on one line beside the cost; otherwise the name wraps freely above a left-aligned cost. Large accessibility sizes stack for all but the shortest names, without a size rule.
- **Below the row.** The type line, Oracle text panel, and artist are left-aligned, as today. The artist is the shown print's (Decision 1).
- **Identifiers** for tests: `card name`, `face name`, `mana cost`, `type line`, `oracle text`, `artist` (Global Constraints).

### Decision 6: No migration, no event, no new dependency

No `user.sqlite` change and no catalog schema change: legalities, release dates, and set types already ship in the bundle. No usage event (Decision 1). No dependency.

### Decision 7: Build on one branch, after approval

The change lands on `main` in phase `planned`, is claimed with `pnpm change:claim improve-ios-card-detail` after the owner approves, and is built on `change/improve-ios-card-detail/a` in its own worktree, groups in order (Coordination for the shared files).

## Coordination

- **Shared files.** `CardDetailView.swift`, `SymbolsAndPrintsTests.swift`, `SearchTests.swift`, `README.md`, and `docs/architecture.md` are shared with `shorten-ios-add-labels` and, for some, `improve-ios-image-viewer` and `add-ios-collection-portability`. In `CardDetailView.swift` this change edits the header and text block, the image's print (to `shownPrint`), the order of sections, and `PrintRowView`'s text column; `shorten-ios-add-labels` edits the add button's label in the same `PrintRowView`, and `improve-ios-image-viewer` edits how the image opens the viewer. Whichever lands second merges the other's lines in; neither needs the other first.
- **UI test lines.** This change rewrites the two lines that read a print row's title as a static text (`SearchTests.swift:59` and `SymbolsAndPrintsTests.swift:74` today), because the title now sits inside the row's show button, and the `row.images` check after it (`SymbolsAndPrintsTests.swift:78-81`), so it still proves no image in the row is labelled once the set symbol sits inside the button. `shorten-ios-add-labels` rewrites the lines that find the add button by "Add One"; they are different lines.
- **Requirements.** This change modifies only "Card Detail On The Phone" and adds "Show A Print On Card Detail" and "Card Legality On The Phone". The new requirements name the add button by role ("its add button"), never by label, so `shorten-ios-add-labels` owns every label. "Print Images In Print Lists" (owned by `shorten-ios-add-labels`) says a card detail row's thumbnail opens the viewer and its add button still adds; this change keeps both, and its row tap is in its own requirement. "Collection Usage Events" (also owned there) defines `card_viewed` as "Card detail opens"; this change's requirement says a print switch records nothing, which agrees.
- **`CardDetailTests.swift` is shared.** This change creates `src/ios/GrimoireUITests/CardDetailTests.swift`, and its cases use two controls the siblings rename: `improve-ios-image-viewer` replaces the viewer's Done with a "Close Enlarged Image" button, and `shorten-ios-add-labels` renames the add button's label from "Add One {title}" to "Add {title}". The file is shared so either sibling may edit it; whichever change lands second updates those lookups in every file it shares, this one included.
- **The `canAdd` comment.** `shorten-ios-add-labels` asked that `CardDetailModel.canAdd`'s comment, which this change owns, say "Add" instead of "Add One"; task 4.3 does it.
- **`docs/development/ios.md` is shared** with all three siblings; this change edits only the Components list in Where Things Live and the UI test switch's list of test files.
- **`scripts/naming/terms.json` is shared** (added 12/22/2026, claimed again). The naming check bans "legacy", and its list of files that may name the MTG format takes each change's own files; `deck-builder-loop` shares it too. This change adds the two legality files, `CardDetailTests.swift`, and the `ios-application` spec its delta goes into.
- **Owned files.** `FlowLayout.swift` and `SymbolText.swift` are owned here; no sibling's write set names them. The look-and-feel change, written later, changes the font and may need `SymbolText.swift`; it waits for this change or shares the file with a re-claim.

## Global Constraints

### Formats

| Key | Label |
| --- | --- |
| `standard` | Standard |
| `alchemy` | Alchemy |
| `pioneer` | Pioneer |
| `historic` | Historic |
| `modern` | Modern |
| `brawl` | Brawl |
| `legacy` | Legacy |
| `timeless` | Timeless |
| `vintage` | Vintage |
| `pauper` | Pauper |
| `commander` | Commander |
| `penny` | Penny |
| `oathbreaker` | Oathbreaker |

In this order, from `LegalityProductRule.Formats`. The catalog's other formats (`competitivebrawl`, `duel`, `future`, `gladiator`, `oldschool`, `paupercommander`, `predh`, `premodern`, `standardbrawl`, `tlr` today) are not shown.

### Status Words And Colors

| `Legality` | Text | Color |
| --- | --- | --- |
| `.legal` | Legal | `Color.grimoire.successText` |
| `.notLegal` | Not legal | `Color.grimoire.muted` |
| `.restricted` | Restricted | `Color.grimoire.warningText` |
| `.banned` | Banned | `Color.grimoire.dangerText` |

### App Strings

| Where | String |
| --- | --- |
| Legality heading | `Legality` |
| Legality row, VoiceOver | `{Format}, {Status}` (`Modern, Legal`, `Standard, Not legal`) |
| Under the list | `Catalog data as of {data date}.` |
| In place of the list | `Legality isn't shown because the catalog data, from {data date}, may predate this card's release on {release date}. An app update with newer catalog data will show it.` |
| Shown tag | `Shown` (drawn upper-cased) |
| Print row show button, hint | `Shows this print above.` |
| VoiceOver announcement after a tap | `Showing {SET} #{number}.` |

Dates are `Nov 27, 2026` style (en-US medium, UTC).

### Accessibility Identifiers

| Element | Identifier |
| --- | --- |
| Name of a single-faced card | `card name` |
| Name of each face | `face name` |
| Each mana cost in the header | `mana cost` |
| Each type line | `type line` |
| Each Oracle text | `oracle text` |
| Artist | `artist` |
| Legality row | `legality {key}` (`legality modern`) |
| A print row's show button | `show {SET} #{number}` |
| A print row (unchanged) | `print {SET} #{number}` |
| Top image (unchanged) | `card image` |

## Interfaces Consumed

- `CatalogCard.legalities`, `.faces`, `.manaCost`; `CatalogPrint.releasedAt`, `.artist`; `CatalogManifest.seed.sourceUpdatedAt` through `appModel.catalog?.manifest`.
- `CatalogSearch.specialPrint`, `catalog.database.read` (same module); `Timestamp.date(from:)`.
- `CardDetailModel.representativePrint`, `.dayText(_:)`, `.dateStyle(timeZone:)`, `.printTitle(_:)`; `PrintRowView`; `SymbolText(_:table:textStyle:)`.
- Tokens: `Color.grimoire.surface`, `.surfaceRaised`, `.accent`, `.border`, `.controlBorder`, `.text`, `.textStrong`, `.muted`, `.successText`, `.warningText`, `.dangerText`; `Spacing.hair`, `.xs`, `.md`; `Padding.panel`; `Radius.xs`, `.md`, `.lg`.

## Interfaces Produced

### `GrimoireData`, `Legality/`

```swift
public struct LegalityFormat: Sendable, Equatable { public let key: String; public let label: String }

public struct LegalityRow: Sendable, Equatable, Identifiable {
    public let format: LegalityFormat
    public let status: Legality
    public var id: String { format.key }
}

public enum LegalityState: Sendable, Equatable {
    case releasePending                         // no released gameplay print: hide the section
    case refreshPending(firstRelease: String)   // `YYYY-MM-DD`
    case current
}

public enum CardLegality {
    public static let formats: [LegalityFormat]                              // Global Constraints, Formats
    public static func rows(_ legalities: [String: Legality]) -> [LegalityRow] // 13, missing → .notLegal
    /// `catalogDataAsOf` is the manifest's `…Z` source time, read by `Timestamp.date(from:)`; nil or
    /// unparseable gives `.current`
    /// when there is a first release.
    public static func state(firstRelease: String?, catalogDataAsOf: String?) -> LegalityState
}

extension Legality { public var displayText: String }   // Legal, Not legal, Restricted, Banned

extension CatalogSearch {
    /// The earliest `released_at` among the card's prints that are not special and are released
    /// on or before `today` (`YYYY-MM-DD`, UTC); nil when none is.
    public func firstGameplayRelease(oracleID: UUID, today: String) async throws -> String?
}
```

### App Target

```swift
// Components/FlowLayout.swift
struct FlowLayout: Layout {
    /// `gaps[i]`: the space between subview `i` and `i + 1` when they share a row; none at a
    /// row's ends. A missing entry is 0.
    var gaps: [CGFloat]
    var lineSpacing: CGFloat         // between rows
    /// The size reported for subviews measured at `sizes` under `proposal`.
    static func size(of sizes: [CGSize], gaps: [CGFloat], proposal: ProposedViewSize,
                     lineSpacing: CGFloat) -> CGSize
    /// Each subview's frame when the parent proposed `proposal` and placed the layout in `bounds`.
    /// Arranges at `min(proposal.width ?? .infinity, bounds.width + 1)` (Decision 3, step 2).
    static func frames(of sizes: [CGSize], gaps: [CGFloat], proposal: ProposedViewSize, bounds: CGRect,
                       lineSpacing: CGFloat) -> [CGRect]
}

// Components/Symbols/SymbolText.swift: FlowLayout(gaps: SymbolText.gaps(pieces), lineSpacing: Spacing.hair);
// its init and existing statics are unchanged. A comment notes gaps are indexed by subview, one per piece.
extension SymbolText {
    /// Spacing.hair between two pieces when either is a symbol, 0 between two words.
    static func gaps(_ pieces: [SymbolSegment]) -> [CGFloat]
}

// Search/CardTextSection.swift: the header, type lines, Oracle panels, and artist, which
// CardDetailView shows and CardTextOverflowTests draws.
struct CardTextSection: View {
    init(card: CatalogCard, faces: [CardDetailModel.Face], table: CatalogSymbolTable, artist: String?)
}

// Components/SurfacePanel.swift
extension View { func surfacePanel() -> some View }

// Search/CardNameRow.swift
struct CardNameRow: View {
    /// `isCardName` gives `.typeHeading`, the header trait, `textStyle: .title2`, and `card name`;
    /// otherwise `.typeHeadline`, `textStyle: .headline`, and `face name`.
    init(name: String, manaCost: String?, table: CatalogSymbolTable, isCardName: Bool)
}

// Search/CardLegalityView.swift
struct CardLegalityView: View { init(section: CardDetailModel.LegalitySection) }

// Search/CardDetailModel.swift, added
enum LegalitySection: Equatable {
    case list(rows: [LegalityRow], asOf: String?)   // asOf: "Catalog data as of {date}."
    case pending(String)                            // the sentence of App Strings
}
private(set) var legality: LegalitySection?        // nil: hidden
private(set) var shownPrintID: UUID?
var shownPrint: EffectivePrint? { get }
func show(_ print: EffectivePrint)
func isShown(_ print: EffectivePrint) -> Bool
static let legalityHeading = "Legality"
static let shownTag = "Shown"
static func legalitySection(rows: [LegalityRow], state: LegalityState, catalogDataAsOf: String?) -> LegalitySection?
static func legalityAccessibilityLabel(_ row: LegalityRow) -> String   // "Modern, Legal"
static func showingAnnouncement(_ print: CatalogPrint) -> String        // "Showing M10 #146."
```

## Risks / Trade-offs

- **The simulator never shows the overlap.** (It did, 12/22/2026: Decision 3.) Then nothing in the layout changes for it, the test stays as a guard over the real text block, and the owner's phone check names the card (Decision 3). The panel's padding and the narrower word gaps change where lines break, which may alone move the text off whatever case the owner hit; the phone check is what tells.
- **The overflow has another mechanism.** A failing test whose cause is not the bounds-versus-proposal mismatch stops the group until the orchestrator amends Decision 3.
- **The rendering test's run time.** About 940 renders (903 for the sweep, 36 for the text sizes). If it takes more than 60 seconds on the simulator, the builder keeps every width but draws one card per width in rotation, and records the time; the test is not dropped.
- **The switch happens out of sight.** With no scroll, the top image and artist change above the screen. The activated row (background, border, and tag) and the announcement say the tap took; the owner chose staying in place over seeing the image (Decision 1).
- **The text column becomes one button**, so UI tests no longer see the row's texts as separate static texts. Two lines change (Coordination). VoiceOver reads the row's texts in one element, with "Shown" and the selected trait.
- **Legality can be out of date** until an app update brings a newer catalog; the data date line and the pending sentence say so. The phone never claims to be current.
- **Shared file merges** with the two sibling changes (Coordination).

## Review Focus

- **The overlap.** The rendering test ran on today's nesting before any layout change, and its result is recorded; a `FlowLayout` placement change exists only if that test failed and the recorded mechanism is the one Decision 3 names; the guard later draws the real `CardTextSection`.
- **Word gaps.** No space between two words but each word's own; `Spacing.hair` only where a symbol meets a piece; no gap at a row's ends; `SymbolTextSpacingTests` seen failing first; search rows' costs unchanged to the point.
- **Legality matches the web.** Formats, order, labels, missing format as Not legal, status words, colors, the special-print rule (reused, not copied), released-by-today, the on-or-before date comparison, and the pending sentence's one phone-specific clause.
- **Show a print.** No nested buttons; the thumbnail, add button, and context menu still work; `card_viewed` is recorded once per opening; the top image, artist, and Add To Collection follow the shown print; the activated row's background, border, and tag, the selected trait, and no scroll.
- **Header.** Name left, cost right; stacked when it does not fit; multi-face rows; the type line and text left-aligned.
- **Accessibility.** Header traits, the cost read as English text, legality rows read as one element, the show button's label, hint, and selected trait, focus staying on the tapped row, the queued announcement.
- **The write set** names every path the tasks touch.

## Open Questions For The Owner

None. The decisions page of 12/17/2026 settled the product choices, and the owner's answer of 12/17/2026 settled the row tap: no scroll (Decision 1). The phone's pending sentence (Decision 2) follows from them.

## Assumptions

- The bundled catalog of 2026-11-27 holds every format of Global Constraints in `legality_formats`; `CardLegality.rows` reads a format it lacks as Not legal anyway.
- PLST #CLB-187 is a Lightning Bolt print by Irina Nordsol, and the newest one is by another artist.
- Lightning Bolt (Legal in Modern, Not legal in Standard), Ancestral Recall (Restricted in Vintage, Banned in Legacy), Fire // Ice (faces `{1}{R}` and `{1}{U}`), and Prodigal Pyromancer stay in the bundled catalog with those values; the UI tests rely on them, as the existing ones rely on Lightning Bolt.
- The simulator's screen scale is 3, so a third of a point is one pixel; `CardTextOverflowTests` reads the window's scale rather than assuming it.

## Owner Approval

The Repository Owner approved the plan on 12/17/2026 on the plans page `phone-feedback-plans` (version 4), together with the other three phone feedback changes, and answered the row-tap question there: show the print, mark the row, and keep the list where it is (Decision 1). The owner chose to commit the plans now and build later, so the build waits for the owner's go-ahead. The owner gave the go-ahead to build, and the build started on 12/22/2026.

## Build Record

The builder records here: each group's test counts, whether each reproduction test failed before its fix (and its message), the rendering test's run time, and the acceptance results.

### Group 2: The Overlap And Word Gaps (12/22/2026)

All runs on iOS 27.2 simulators at 3x.

- **First try, wrong.** `CardTextOverflowTests` as first written passed on the unchanged layout (903 width runs, 36 text-size runs, and 2,480 more cards), and was recorded as "not reproduced". The group review showed why it could not fail there: its nesting left out the full-width card image and Add To Collection, so SwiftUI offered the text the narrow width it had just reported, which hides the fault; and its strip was too short to see an extra row at the largest text sizes.
- **2.1, reproduced.** With a full-width line in the nesting, a whole row checked below the text, and the artist laid out but not drawn, 2 of 1,133 bundled cards (one in 30 of those with more than 30 characters of text, so not the whole catalog) at 393 points and `.large` drew a row past the reported height on the unchanged layout: Emissary Green (ink 7.0 points below the text's bottom) and Mirror Mockery (5.7). Both joined the test's cards. Over 300 to 400 points in thirds they failed at 90 and 104 of 301 widths; the first three cards at none. The width, text-size, and late-symbols tests all failed.
- **2.2, the mechanism.** `FlowLayout` asked whether a word fits with `row.width + gap + size.width`, but kept the row's width as `row.width += gap + size.width`. In thirds of a point the two sums can differ in the last bit. Placed at exactly the width it had reported, a row's last word no longer fitted and went to a row the reported height did not count. The bounds equal the reported width, so this is a variant of the Context's hypothesis; the orchestrator amended Decision 3.
- **2.3, the fix.** One expression both checks and keeps the row's width, and placing breaks rows at `min(proposal.width ?? .infinity, bounds.width + 1)`. With only this change and the old word gaps, all five cards passed at all 301 widths and the 1,133 cards gave none, so the fix does not lean on the word gaps. `FlowLayoutTests` holds widths in thirds that fail with the old arithmetic, in bounds equal to the reported width and a third of a point narrower.
- **The test can fail.** With placement broken to 4 points narrower than its bounds, the text-size test marked runs at 11 of the 12 sizes, `.accessibility5` included.
- **Run time.** Drawing every card at every width takes about 80 seconds, so, as Risks allows, the kept width test draws one card per width in rotation (301 runs, each card meeting every third of a point), after the full sweep of the final code passed. The file takes about 23 seconds. It gives way between renders: without that it held the main actor and other tests' 5-second waits ran out.
- **2.4 and 2.5.** Failing first: "This creature deals 1 damage to any" was 286.3 points against 273.3 as plain `Text`, "Invented: deal 3 damage to any target." 305.3 against 292.3 (allowed: 2.3), and `gaps` gave a hair between words. After the fix they measure 274.3 and 293.3. `{2}{R}` is its symbols plus a hair before and after.
- **2.6:** `pnpm ios:test` on the iPhone 17 simulator: 646 passed, none failed.

### Group 3: Legality In `GrimoireData` (12/22/2026)

- **3.1 and 3.2, failing first:** the tests did not compile without the code; the build stopped at 3.2's file ("value of type 'CatalogSearch' has no member 'firstGameplayRelease'"), so no error of 3.1's was seen. With it, `CardLegalityTests` (8 tests) and `FirstGameplayReleaseTests` (6 tests) pass. `sparkToken` (a blank token) joins the cards with only special prints.
- **The bundled catalog, read with the same rule on 12/22/2026:** of 39,412 cards, 2,884 have no released gameplay print (the section is hidden) and 9 were first released on or after the catalog data date (the pending sentence). The query finds the card by its unique id and its prints by the `prints_by_oracle` index. A print with no release date is left out because SQL's `NULL <= today` is not true; no test covers it, since no fixture or bundled print lacks a date.
- **3.3:** `pnpm ios:test` on the iPhone 17 simulator: 660 passed, none failed, 259 of them in `GrimoireDataTests`. One test was renamed after that run, and its file rerun.
- **An independent check by the group's reviewer:** the web's special-print and is-released rules, written again from the C# source and run over the committed seed's 120,276 prints, give the same first release and the same 13 statuses for every card.

### Group 4: Card Detail Model (12/22/2026)

- **4.1 and 4.2, failing first:** the new cases in `CardDetailModelTests` did not compile without the code ("value of type 'CardDetailModel' has no member 'legality'", "has no member 'isShown'"). With it, all 24 tests of the file pass.
- `legalitySection` hides the section when a pending release has no readable date to name; the catalog build writes none such.
- **4.3:** `canAdd`'s comment names Add.
- **4.4:** `pnpm ios:test` on the iPhone 17 simulator, after the review's fixes: 668 passed, none failed.
- **A flaw found by the group review and fixed:** the search's representative print was not observed, though it can arrive after the screen has drawn, so a card opened without a representative whose newest print is special (about 281 cards) could keep that print at the top while another counted as shown.

### Group 5: Card Detail Screen (12/22/2026)

- **5.1, failing first:** all 8 cases of `CardDetailTests` failed on the old screen (no `card name`, `oracle text`, legality rows, or show buttons). With the screen all 8 passed; the review added 2 more.
- **5.1's wording corrected:** the Oracle text sits inside its panel, so it starts the panel's 16-point padding past the name, not within 1 point of it, and the artist's frame starts at its icon's ink, 1.7 points in. The task says so now.
- **A trap in the tests:** a button scrolled behind the status bar counts as hittable, and its taps are lost. The test scrolls until Add To Collection is below the title bar.
- **5.3:** `CardTextOverflowTests` hosts `CardTextSection`. Its 5 tests pass. With `FlowLayout` placing rows a hair narrower than it counted, 4 of the 5 fail with 34 issues, Emissary Green and Greater Morphling among them. The fifth only measures the artist's place. The section always fills the width, so the late-symbols case compares pictures instead of sizes.
- **Found in the screenshots and fixed:** the hidden Shown tag left an empty line under every title too long to have it beside. About 16,000 of the 120,000 prints have a set code and number of 8 characters or more together, such as PLST #CLB-187. Below such a title the tag now takes a line only while shown.
- **Found by the group review and fixed:** with the tag's line coming and going, a tap on a row below the shown one moved the list, by 25 points on the iPhone 17e one text size above the default, where most titles have the tag below them. `RowHold` now holds the tapped row. `testTheTappedRowStaysPutAtALargerTextSize` fails without it ("596.99" against "621.99") and passes with it on a narrow and a wide phone. A recording of the tap has no frame where the row is elsewhere.
- **Also from the review:** a blank artist (880 prints on 801 cards) draws no artist line; `testTheTopOfTheScreenFollowsTheShownPrint` checks that the artist and Add To Collection follow the tap, on a print by another artist; a long press on the show button opens the menu and shows nothing. The Add To Collection check had matched the screen behind the form, so it now looks for the form's own text. `CardDetailTests` has 10 cases. No test reads the top image's URL, which the offline test mode never loads, nor the heading's header trait, which XCUITest does not expose.
- **A collision:** another change's test run was driving the iPhone 17 simulator at the same time, which failed two tests by tapping over them. The runs after that used the iPhone 17e and iPhone 18 Pro Max.
- **5.7:** `pnpm ios:test` on the iPhone 18 Pro Max simulator: 679 passed, none failed. On the iPhone 17e the same code had 677 pass and 2 fail, `testAddTwoCardsWithReturnAndUndoTheNewest` ("No log row for Counterbalance") and `testAnOtherPrintsRowAddsThatPrint` ("No Other Prints row"). Both are in Add Cards, and both fail there the same way on the code before this change (47ad31ea).
- **5.7 screenshots** (iPhone 17 light, iPhone 17e dark, kept outside the repository): Lightning Bolt's header, panel, Legality, and shown rows in both modes; Fire // Ice; Prodigal Pyromancer at the largest accessibility size; Chani, Blade of Sietch Tabr, released 11/30/2026, with the pending sentence.

### Whole Change (12/22/2026)

- **Found by the whole-change review and fixed:** the print list found the shown row by working out the shown print again for every row. For a basic land, about 950 prints, with an owned print deep in the list, the reviewer timed one pass at 128 ms optimized and 294 ms in a Debug build at row 600, on the Mac. The ID is now read once (0.2 ms).
- **Search rows:** 371 cards have a two-part cost such as `{1}{R} // {1}{U}`, whose " // " is text, so those costs are 2 points narrower in search rows; the plan had called every cost symbols only.
- **`scripts/naming/terms.json`** will conflict with `deck-builder-loop`, which adds to the end of the same list. Whichever merges second keeps both sets of lines.
- **The iPhone 17e's two failures** stand with `main`'s Add Cards fix merged in. A recording shows the cause: on that short screen the tests' swipe starts on the keyboard, so the list never scrolls. The app is not at fault.

### Acceptance (12/22/2026)

Code at 4c1517cb, with `main` at c7720ff5 merged in:

- `pnpm ios:test`, iPhone 18 Pro Max simulator: 681 passed, none failed.
- `pnpm validate`: passed in 10m55s (6 .NET tests in each of two assemblies are explicit and did not run).
- `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec`, `pnpm run check:docs`, `openspec validate improve-ios-card-detail --strict`, and `git diff --check`: passed.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/17/2026) | Independent subagent plan reviewer, with macOS layout experiments (real `FlowLayout` in card detail's nesting, 300 to 400 points in thirds, 4,212 placements) | Three material, nine minor. Material: (1) the overlap's cause was unproven: placement always equalled the reported size and rows never changed, so the plan's fix was speculative; (2) wide word gaps, a real defect: each word keeps its trailing space and `FlowLayout` adds `Spacing.hair` more (287 against 274 points for one line), wrapping Prodigal Pyromancer's "target." at 361 points; (3) `CardDetailTests.swift` was owned though its cases use the viewer's Done and the "Add One" label, which the siblings rename. Minor: `Timestamp.date(from:)` takes only `…Z`; the tap-area wording overreached; the UI test line is `SymbolsAndPrintsTests.swift:74` and the `row.images` check needed naming; panel padding is `Padding.panel`; move VoiceOver focus after the scroll; the `canAdd` comment says "Add One"; `docs/development/ios.md` lists Components and the UI-testing files; no scenario for an unknown data date; Master of the Hunt is not among the longest texts. Both flagged calls (scroll to the top, the pending sentence) confirmed sound | All applied. (1) Context and proposal call the cause a hypothesis; Decision 3 runs `CardTextOverflowTests` first on the simulator in today's real nesting at 300 to 400 points and at 361 points at every text size; a failure with the named mechanism gets `min(proposal.width ?? .infinity, bounds.width + 1)` and `FlowLayoutTests` as a regression test of that contract; a pass ships no layout change for it, keeps the test as a guard over the new `CardTextSection`, and the owner's phone check asks for the card. (2) Decision 3's word gaps: `FlowLayout(horizontalSpacing: 0, lineSpacing: Spacing.hair)`, symbols padded by half a hair, `SymbolTextSpacingTests` failing first, and a scenario. (3) `CardDetailTests.swift` shared, with a Coordination entry. Minors: the parser named and the offset case dropped; the spec names the text as the tap target and Decision 1 declines a whole-row tap; task 5.6 names line 74 and lines 78-81; `Padding.panel`; `AccessibilityFocusState` on the top image; task 4.3 rewords `canAdd`'s comment; `docs/development/ios.md` shared, task 6.3; an unknown-date scenario; the test cards are picked by a stated rule (Decision 3) |
| Plan 2 (12/17/2026) | Same reviewer | One material, four minor. Material: padding each symbol by half a hair added 2 points to every search cost and indented a line starting with a symbol, contradicting "search rows' costs keep their look" and task 2.5's `{2}{R}` case. Minor: a 1-point plain-text tolerance would be flaky with per-word pixel rounding; task 2.1 should also assert the artist starts below the Oracle text and draw once with the empty symbol table, then the loaded one, as `load()` delivers them; the announcement could be cut off by the focus move; leave the siblings' write sets to the orchestrator | All applied. No padding: `FlowLayout(gaps:lineSpacing:)` takes a gap per neighboring pair from `SymbolText.gaps(_:)` (`Spacing.hair` when either piece is a symbol, 0 between words, none at a row's ends), so `{2}{R}` stays its symbols plus `Spacing.hair`; the spec's symbol-gap sentence follows the rule. Tolerance 2 points in task 2.5 and the scenario; task 2.1 asserts `artist.minY >= oracle.maxY` and adds the empty-then-loaded run; the announcement is queued after the focus move. No sibling write set was touched |
| Plan 3 (12/17/2026) | Same reviewer, confirmation | None. Minor (3): the `{2}{R}` check needs a `1 / displayScale` allowance; the plain-text bound should be one pixel per word, not 2 points flat; `SymbolText` should say in a comment that gaps are indexed by subview, one per piece | All three applied (Decision 3, task 2.5, the plain-text scenario). **Closed: no further material findings** |
| Owner answer 12/17/2026: no scroll | The Repository Owner, on the plans page (version 4), approving the plans | The row tap shows the print, marks the row as activated, and leaves the reader where they are: "scrolling to the top I can see being annoying" | Decision 1: no scroll, VoiceOver focus stays on the tapped row (no `AccessibilityFocusState` move), the queued announcement stays; the shown row gets a `surfaceRaised` background with a 1-point `accent` border beside its Shown tag, every row padded alike; hint "Shows this print above."; the spec scenario, tasks 5.1, 5.5, and 7.3, and the Risks updated |
| Plan 4 (12/17/2026) | Same reviewer, confirmation of the no-scroll revision | None. Minor (2): at accessibility text sizes moving another row's Shown tag can change that row's height, so `testTappingAPrintRowShowsThatPrint` stays at the default text size; the list's dividers sit against the shown row's accent border | Builder notes: keep the stay-put test at the default text size and say so in the test; hide the divider on either side of the shown row so its border stands alone. No further material findings |
| Group 2, round 1 (12/22/2026) | Independent subagent, T2, with macOS runs of the old and new `FlowLayout` | Two material, four minor. Material: (1) the overlap has a cause, a rounding difference between two sums of a row's width, and the test's nesting hid it; (2) the ink check could not see an extra row at the four largest text sizes. Minor: an undrawn strip passed; the late-symbols run did not prove the symbols arrived; an offset a point off; spelling | All applied: the test rebuilt and seen failing on the unchanged layout, Decision 3 amended, the fix and its arithmetic test added, the Build Record corrected |
| Group 2, round 2 (12/22/2026) | Same reviewer, confirmation, with 100,000 random layouts through the statics | None. Minor (4): the scan's sample unstated; a run time; task 5.3 would undo the test's nesting; task 2.3's numbers | All applied. **Closed: no further material findings** |
| Group 3 (12/22/2026) | Independent subagent, T2, with its own run of the web's rules over the seed | None. Minor (3): a test's name claimed more than it proves; undated prints untested; the quoted failure is 3.2's alone | All applied (the test renamed, the two notes added). **Closed: no further material findings** |
| Group 4 (12/22/2026) | Independent subagent, T1 | None. Minor (3): the search's representative print unobserved; the pending test could not catch swapped dates; the data date's UTC day barely tested | All applied. **Closed: no further material findings** |
| Group 5 (12/22/2026) | Independent subagent, T1 | Showing a print could move the tapped row, when the row above lost its Shown tag's line or the artist's name wrapped | `RowHold` keeps the tapped row still, with a test that fails without it. Minor (5): a blank artist drew an icon alone; the Fire // Ice heading check could match the title bar; the form check could match the screen behind it; no test that the artist follows; a long press untested. All applied. Confirmation: no material findings; minor (3): the hold could correct twice at the bottom of the content and could outlive the tap, so it now keeps the row's place on the screen and ends after half a second; stale wording. All applied. **Closed: no further material findings** |
| Whole change (12/22/2026) | Fresh independent subagent, T2, including `openspec-verify-change`'s checks | Finding the shown row was quadratic in the number of prints, a stall on basic lands | The ID is read once. Minor (3): UI tests pinned values a catalog refresh changes; "symbols only" was wrong for 371 costs; `terms.json` will conflict with `deck-builder-loop`. The first two applied, the third recorded. Confirmed on 4c1517cb. **Closed: no further material findings** |
