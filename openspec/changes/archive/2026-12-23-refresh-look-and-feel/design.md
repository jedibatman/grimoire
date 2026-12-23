## Context

The owner's phone check on 12/17/2026 asked for a different heading font and for rarity to show on set symbols. The owner split that feedback into four changes; this is the look-and-feel one. On a second decisions page the same day, after simulator screenshots of five heading fonts and two rarity styles, the owner chose "B. SF (System Font)" and "1. Colored Symbol". The owner's words on the font: "it looks too much like times new roman ... I dont like the one that is used for the card names. I can see value in having more than one font".

What exists today:

- **Phone type.** `src/ios/Grimoire/Design/Typography.swift` maps the web's type tokens to Dynamic Type styles. `Font.typeTitle` is `.system(.largeTitle, design: .serif, weight: .medium)` and `Font.typeHeading` is `.system(.title2, design: .serif, weight: .medium)`. `NavigationTitleStyle.apply()`, called once from `GrimoireApp`, sets `UINavigationBar.appearance()`'s large and inline title fonts to the system serif at medium weight (`.largeTitle` and `.headline`), scaled by `UIFontMetrics`. `.typeHeading` sets card detail's card name and its "Prints" heading, group detail's heading (`Collection/GroupDetailView.swift:144`), and the About screen's heading (`Settings/AboutView.swift:23`); nothing uses `.typeTitle` yet. `src/ios/GrimoireTests/DesignTokensTests.swift` pins both fonts (`typeFollowsTheTypeMapping`, `navigationTitlesUseTheSystemSerifAtMediumWeight`). Nothing else in `src/ios` names the serif design.
- **The web's type.** `h1` and `h2` use `--font-serif` (`Georgia, "Times New Roman", serif`). The owner keeps that on the website.
- **Palette and generation.** Every colour is a token in the three palette blocks at the top of `src/frontend/src/app/styles.css` (light, dark for a dark system, dark by choice). `src/frontend/src/app/palette.test.ts` requires the same token names in every block, identical dark blocks, contrast pairs (text 4.5:1, indicators 3:1), and no literal colour elsewhere. `--set-badge-bg` (`#f3eee4`) and `--set-badge-text` (`#1d1a24`) have the same value in all three blocks, so the set badge is light in every theme. `scripts/ios/design-tokens.mjs` turns every palette token into a colour set `Grimoire/<camelName>` and a `Color.grimoire.<camelName>` member in `src/ios/Grimoire/Design/DesignTokens.generated.swift`; `scripts/ios/design-tokens.test.mjs` pins the list of palette names (`PALETTE`) and fails when the committed files drift. `DesignTokensTests.paletteNames` lists the colour sets the app must hold.
- **Phone set symbols.** `src/ios/Grimoire/Components/Symbols/SetSymbol.swift` draws a 32-point badge on `setBadgeBg` with a `border` stroke, holding the set's template-rendered image at 70%, tinted `setBadgeText`; without an image, the upper-cased code in `.typeMicro`. It is hidden from VoiceOver. Every set image in `Symbols.xcassets/SetIcons` is a single-colour template image. The two callers are `Search/CardDetailView.swift:186` (card detail's print rows) and `Collection/ChoosePrintingSheet.swift:133`; both have the print as an `EffectivePrint`, whose `base.rarity` is `CatalogPrint.rarity: String?` with the catalog's values `common`, `uncommon`, `rare`, `mythic`, `special`, and `bonus`.
- **Web set badges.** `src/frontend/src/shared/cards/SetBadge.vue` is a decorative (`aria-hidden`) 2rem box (2.75rem at `size="lg"`) on `--set-badge-bg` with a `--border` border, holding Scryfall's `icon_svg_uri` as an `<img>` at 70% (`loading="lazy"`, `referrerpolicy="no-referrer"`), or the code drawn by CSS. An `<img>` draws the SVG in its own colours (black), and CSS `color` cannot reach inside it. Callers: `features/catalog/CatalogPrintRow.vue:42` (`print: CatalogPrint`), `features/catalog/CatalogDetailView.vue:309-313` (`shownPrint: CatalogPrint`, `size="lg"`), `features/collection/CollectionCardForm.vue:184` (`print: PrintSummary` from `formState.ts`, which has no rarity today), and `features/decks/DeckCanvas.vue:439` (`displayPrint: DeckPrintResponse`, which has `rarity`). Every API print type the callers read already carries `rarity: string | null`.
- **The web's Content Security Policy.** The shell sends `frame-ancestors 'none'; img-src 'self' data: https://cards.scryfall.io https://svgs.scryfall.io` (`src/backend/Grimoire.Server/Http/SpaHosting.cs`) and no `default-src`, `style-src`, or `connect-src`. The browser tests answer every `svgs.scryfall.io` request with a grey (`#555`) rectangle SVG (`src/frontend/e2e/support/fixtures.ts`, `requestGuard`).
- **Whether `svgs.scryfall.io` sends CORS headers** cannot be checked from here (no network), and this design does not depend on it (Decision 6).

## Goals / Non-Goals

**Goals:** phone headings, card names, and screen titles in the system font with Dynamic Type; rarity shown by the colour of the set symbol on the phone and the website, from shared palette tokens that hold their contrast on the badge; no new request, host, dependency, or policy change.

**Non-Goals:** the website's headings (they stay Georgia); a second heading font or a font file; rarity rings, rarity text, or rarity read aloud (the symbol stays decorative); the deck canvas's set badge (Coordination); card symbol colours; the badge's size, border, or background; collection rows and Quick Add's lists, which show no set symbol; events; anything in a package.

## Decisions

### Decision 1: Phone headings use the system font at semibold weight (owner, 12/17/2026)

`Font.typeTitle` becomes `.system(.largeTitle, design: .default, weight: .semibold)` and `Font.typeHeading` becomes `.system(.title2, design: .default, weight: .semibold)`, the values in the sample the owner approved. `NavigationTitleStyle` builds its large (`.largeTitle`) and inline (`.headline`) title fonts as `UIFont.systemFont(ofSize: <the style's point size at the default text size>, weight: .semibold)` scaled by `UIFontMetrics(forTextStyle:)`, so titles follow Dynamic Type as today. Body, headline, caption, and stat styles do not change. Semibold over the body's regular weight keeps the owner's "more than one font" as a contrast of weight inside one family. The owner declined the other four samples on the decisions page.

### Decision 2: Phone only (owner, 12/17/2026)

The website keeps `--font-serif` for `h1` and `h2`. The phone's spec no longer says its headings follow the web's serif; the design system guide says the phone departs from the web here on the owner's choice.

### Decision 3: Rarity is the colour of the set symbol (owner, 12/17/2026)

A set symbol is drawn in its print's rarity tint on the unchanged light badge: uncommon silver, rare gold, mythic orange-red. Common, special, bonus, a missing rarity, and any other value stay plain: the badge text colour on the phone, the symbol's own colours on the website (black, as today). Case is ignored (the phone lower-cases with `TextCase.lower`, the web with `toLowerCase()`), as the web's rarity filter already compares rarities (`features/catalog/prints.ts`). The owner declined Phoenix's coloured ring around the badge.

### Decision 4: Three palette tokens, the same in every theme, at least 3:1 on the badge (12/17/2026)

The tints are palette tokens so the phone and the website share one value (AGENTS.md: governed colours come from the palette). They sit on `--set-badge-bg`, which is the same in every theme, so each token has one value in all three blocks. A set symbol is a graphic, not text, so the limit is WCAG 1.4.11's 3:1 against the badge. The owner's sample tints were about uncommon `rgb(0.42, 0.47, 0.53)`, rare `rgb(0.66, 0.52, 0.20)`, and mythic `rgb(0.82, 0.33, 0.11)`; the sample's rare reached only 2.99:1, so it is darkened slightly, and the other two keep the sample's value (Global Constraints, "Rarity Tints").

The code fallback (a set with no image) stays in `--set-badge-text` on both platforms: it is text, which needs 4.5:1, and the tints are tuned as graphics.

### Decision 5: The phone tints the template image (12/17/2026)

`SetSymbol` gains a `rarity: String?` argument with no default, so a caller cannot forget it and a new caller added by a sibling change fails to compile until it passes one. `SetSymbol.tint(rarity:)` maps the rarity to `Color.grimoire.rarityUncommon`, `.rarityRare`, `.rarityMythic`, or `.setBadgeText`. The image keeps `.renderingMode(.template)` and takes `.foregroundStyle(SetSymbol.tint(rarity:))`; the code fallback keeps `setBadgeText`. The badge stays hidden from VoiceOver. The two callers pass `print.base.rarity`.

### Decision 6: The website tints the `<img>` with an SVG filter inside the badge (12/17/2026)

When the badge has an image and a tinted rarity, it holds a zero-size inline `<svg>` with one `<filter>`: `<feFlood>` in the rarity's tint followed by `<feComposite in2="SourceAlpha" operator="in">`, with `color-interpolation-filters="sRGB"`, so the output is the tint wherever the symbol is drawn and transparent elsewhere. The `<img>` takes `filter: url(#<id>)` through a `:style` binding, with a per-badge id from Vue's `useId()`, so ids never repeat on a page. The flood colour comes from a scoped style rule per rarity (`flood-color: var(--rarity-…)`), so no literal colour leaves the palette. The image is still the same lazy `<img>` from the API's link, so the request, the host, `img-src`, and the referrer policy are unchanged; the filter is defined in the page, so it needs no CORS. A browser that cannot resolve the filter reference ignores it (Filter Effects Level 1: a reference to a missing or invalid filter is ignored), so the symbol shows untinted, as today.

Alternatives declined:

- **`mask-image: url(<svgs.scryfall.io link>)` over a tinted background.** CSS mask images are fetched in CORS mode, and whether `svgs.scryfall.io` sends CORS headers is unknown here. A mask that fails to load counts as a transparent mask, which hides the symbol entirely, a worse failure than no tint.
- **Fetching the SVG and inlining it.** Needs CORS too, and putting a third party's SVG markup into the page needs a sanitizer.
- **A chain of CSS colour filters** (`brightness`, `sepia`, `hue-rotate`, …). It only approximates a colour, so the palette test could not hold the drawn colour to the token.
- **Serving the phone's bundled set SVGs from the app** for a same-origin mask. That moves the images under `src/contracts/` or adds a route, far beyond a colour change.

### Decision 7: Which web badges are tinted (12/17/2026)

`SetBadge` takes `rarity?: string | null`, default `null` (plain), because the deck canvas, owned by the building change `deck-builder-loop`, cannot pass one in this change. Catalog print rows pass `print.rarity`, the catalog detail's featured print passes `shownPrint.rarity`, and the collection card form passes `print.rarity`. `PrintSummary` gains `rarity: string | null`: `summaryFromCatalogPrint` copies the catalog print's, and `summaryFromItem` gives `null` (it also gives no icon, so that badge shows the code either way).

### Decision 8: Tests (12/17/2026)

- **Tokens.** `palette.test.ts` holds each rarity token to 3:1 against `--set-badge-bg` in both palettes, and requires the three tokens and `--set-badge-bg` to have one value in every block. `design-tokens.test.mjs` and `DesignTokensTests.paletteNames` list the three new colour sets; `DesignTokensTests` also checks each resolves to the same colour in light and dark and reaches 3:1 on `setBadgeBg`.
- **Phone type.** `DesignTokensTests` pins the new fonts and checks the navigation titles are the system font's family, not the serif's, at semibold weight, and that the large title's size follows Dynamic Type as before.
- **Phone tint.** `SymbolViewsTests` checks the mapping. `SymbolImagesTests` renders `SetSymbol` for `m10` with `ImageRenderer` in light and dark mode and finds the tint's colour among its pixels for each tinted rarity, and `setBadgeText` for a plain one.
- **Web.** `presentation.test.ts` checks the mapping. `SetBadge.test.ts` checks the markup: the `data-rarity` attribute, the filter, distinct ids, no filter for a plain rarity or a badge without an image, and `aria-hidden`. `formState.test.ts` checks the summary's rarity. A new browser test, `e2e/set-badge-rarity.e2e.ts`, screenshots set badges on Lightning Bolt's catalog detail and reads their centre pixel, proving Chromium draws the tints (the test fixtures serve a grey rectangle for every set icon, so an untinted symbol reads `#555`).
- **Browsers the tests do not run.** The browser tests run Chromium only in CI, so the builder runs the new test once locally under Playwright's WebKit and Firefox (task 5.9) and looks at the catalog print list in Safari and Firefox on a Mac against the `grimoire-validate` stack, where the real Scryfall icons load (task 5.8). The featured print's and the form's badges are checked by their markup; their drawn colour is the same markup the print rows prove.

### Decision 9: No API, events, or migration (12/17/2026)

Rarity is already in every API print the web reads and in the phone's bundled catalog. No generated contract, usage event, `user.sqlite` migration, or catalog schema changes.

### Decision 10: One contributor, one branch, after approval (12/17/2026)

The change lands on `main` in phase `planned`, is claimed with `pnpm change:claim refresh-look-and-feel` after the owner approves, and is built on `change/refresh-look-and-feel/a` in its own worktree, groups in order. It does not wait on its siblings.

## Global Constraints

### Rarity Tints

| Token | Swift | Value | On `--set-badge-bg` `#f3eee4` | Owner's sample |
| --- | --- | --- | --- | --- |
| `--rarity-uncommon` | `Color.grimoire.rarityUncommon` | `#6b7887` | 3.90:1 | `#6b7887` (3.90:1) |
| `--rarity-rare` | `Color.grimoire.rarityRare` | `#9c7b2e` | 3.44:1 | `#a88533` (2.99:1) |
| `--rarity-mythic` | `Color.grimoire.rarityMythic` | `#d1541c` | 3.64:1 | `#d1541c` (3.64:1) |

Ratios are WCAG contrast ratios, computed as `palette.test.ts` computes them. Each token is written after `--set-badge-text` in all three palette blocks, with the same value in each. The badge's border is `--border`, unchanged; on the dark page background the badge itself is unchanged.

| Rarity (case ignored) | Phone | Web |
| --- | --- | --- |
| `uncommon` | `rarityUncommon` | `--rarity-uncommon` |
| `rare` | `rarityRare` | `--rarity-rare` |
| `mythic` | `rarityMythic` | `--rarity-mythic` |
| `common`, `special`, `bonus`, any other value, nil or `null` | `setBadgeText` | untinted (no filter) |
| no set image (code fallback), any rarity | code in `setBadgeText` | code in `--set-badge-text` (no filter) |

### Type Mapping Changes

| Swift | Before | After |
| --- | --- | --- |
| `Font.typeTitle` | `.system(.largeTitle, design: .serif, weight: .medium)` | `.system(.largeTitle, design: .default, weight: .semibold)` |
| `Font.typeHeading` | `.system(.title2, design: .serif, weight: .medium)` | `.system(.title2, design: .default, weight: .semibold)` |
| Navigation bar large title | system serif, medium, `.largeTitle` | `UIFont.systemFont(ofSize:weight: .semibold)` at `.largeTitle`'s default size, scaled by `UIFontMetrics(forTextStyle: .largeTitle)` |
| Navigation bar inline title | system serif, medium, `.headline` | the same at `.headline` |

The other rows of the design system guide's type table are unchanged.

### Web Markup

```vue
<span class="set-badge" :data-size="size" :data-rarity="tint ?? undefined" aria-hidden="true">
  <svg v-if="tint" class="set-badge-filter" width="0" height="0" focusable="false">
    <filter :id="filterId" color-interpolation-filters="sRGB">
      <feFlood class="set-badge-flood" />
      <feComposite in2="SourceAlpha" operator="in" />
    </filter>
  </svg>
  <img v-if="icon" :src="icon" alt="" loading="lazy" referrerpolicy="no-referrer"
       :style="tint ? { filter: `url(#${filterId})` } : undefined">
  <span v-else class="set-badge-code" :data-code="setCode.toUpperCase()" />
</span>
```

The filter's `<svg>` comes before the `<img>`, so the filter is defined before the element that references it. `tint` is `setSymbolTint(rarity)` when the badge has an image, else `null`. `filterId` is `set-badge-tint-` followed by `useId()` with every character outside `A-Z`, `a-z`, `0-9`, `_`, and `-` replaced by `-`. The scoped styles add `.set-badge-filter { position: absolute; width: 0; height: 0; overflow: hidden; }` (not `display: none`, which stops some browsers from using the filter) and one rule per rarity, `.set-badge[data-rarity="uncommon"] .set-badge-flood { flood-color: var(--rarity-uncommon); }`, and the same for `rare` and `mythic`. Nothing else in the component changes.

### Browser Test Values

`e2e/set-badge-rarity.e2e.ts`, signed in against the catalog server as `catalog-journeys.e2e.ts` is, opens Lightning Bolt's catalog detail and reads the set badge image of these print rows of the fixture catalog (`tests/Fixtures/catalog/catalog.v1.data.sql`):

| Row | Rarity | Expected centre pixel |
| --- | --- | --- |
| TLE #32 | mythic | `--rarity-mythic` |
| STA #105 | rare | `--rarity-rare` |
| CLU #141 | uncommon | `--rarity-uncommon` |
| SLD #IFIYW-2 | common | `#555555` (the fixture rectangle, untinted) |

Each channel may differ by at most 3 of 255. The expected token values are read from the page with `getComputedStyle(document.documentElement)`. If a listed row is collapsed or nested out of view in the fixture's layout, the builder expands its group first; if the fixture lacks it, the builder uses another print of that rarity from the same card and records the swap in the Build Record.

## Interfaces Consumed

- `CatalogPrint.rarity: String?` through `EffectivePrint.base` (`GrimoireData`); `CatalogSymbolTable`; `Color.grimoire.setBadgeBg`, `.setBadgeText`, `.border`; `Radius.sm`; `Spacing.hair`.
- `UINavigationBar.appearance()`, `UIFontDescriptor.preferredFontDescriptor(withTextStyle:compatibleWith:)`, `UIFontMetrics`.
- Web: `CatalogPrint['rarity']`, `safeHttpsUrl` (`shared/cards/presentation.ts`), Vue's `useId`.
- The test helpers already in `SymbolImagesTests` (`luminance`, `contrast`) and the e2e `requestGuard` fixture.

## Interfaces Produced

### Phone

```swift
// Typography.swift
extension Font {
    static let typeTitle: Font    // .system(.largeTitle, design: .default, weight: .semibold)
    static let typeHeading: Font  // .system(.title2, design: .default, weight: .semibold)
}
enum NavigationTitleStyle {
    @MainActor static func apply()   // unchanged signature; system font, semibold
    static func titleFont(_ style: UIFont.TextStyle, compatibleWith traits: UITraitCollection? = nil) -> UIFont
}

// SetSymbol.swift
struct SetSymbol: View {
    init(setCode: String, table: CatalogSymbolTable, rarity: String?)
    /// The symbol's colour for a print's rarity (Global Constraints, "Rarity Tints").
    static func tint(rarity: String?) -> Color
    static func imageName(setCode: String, table: CatalogSymbolTable, bundle: Bundle = .main) -> String?  // unchanged
}

// DesignTokens.generated.swift (generated)
struct GrimoirePalette {
    let rarityUncommon: Color, rarityRare: Color, rarityMythic: Color
}
```

### Web

```ts
// shared/cards/presentation.ts
export type SetSymbolTint = 'uncommon' | 'rare' | 'mythic'
/** The tint of a print's set symbol, or null for a plain one; case is ignored. */
export function setSymbolTint(rarity: string | null | undefined): SetSymbolTint | null

// shared/cards/SetBadge.vue props
{ setCode: string; iconSvgUri: string | null; rarity?: string | null; size?: 'sm' | 'lg' }  // rarity defaults to null

// features/collection/formState.ts
interface PrintSummary { /* existing fields */ rarity: string | null }
```

## Coordination

- **`src/ios/Grimoire/Search/CardDetailView.swift` and `src/ios/Grimoire/Collection/ChoosePrintingSheet.swift`** are shared with `improve-ios-card-detail`, `improve-ios-image-viewer`, and `shorten-ios-add-labels`. This change only adds `rarity: print.base.rarity` to the one `SetSymbol(...)` call in each. If a sibling adds another `SetSymbol` caller, whichever change merges second passes the rarity there; the missing argument fails the build, so it cannot be missed.
- **Card names.** `improve-ios-card-detail` sets the card name in `.typeHeading`; it becomes the system font with this change, which is what the owner asked for. Neither change edits the other's files for it.
- **`docs/design/design-system.md`** is shared with `add-collection-backup-format`, `deck-builder-loop`, and `improve-ios-image-viewer`. This change edits the Visual Direction's Palette and Type bullets, the iPhone Mapping's Type table and the sentence under it, and adds a Set Symbols section under Component Conventions after Badges.
- **`src/frontend/src/app/styles.css`** is shared: this change only adds three lines to each palette block.
- **The deck canvas.** `deck-builder-loop` (building) owns `src/frontend/src/features/decks/**`, so its `SetBadge` stays untinted here. Its `displayPrint` already has `rarity`, so the fix is one attribute, `:rarity="card.entry.card.displayPrint.rarity"`; the orchestrator passes that to `deck-builder-loop` as a request, or it becomes a follow-up change after `deck-builder-loop` archives. The new requirement names the pages it covers, so it is true without the deck canvas.
- **Requirements.** This change modifies "Design System On The Phone" and "Card And Set Symbols On The Phone" in `ios-application` and adds "Set Symbol Rarity Tint" to `vue-frontend-application`. No active change's delta names any of them (checked 12/17/2026 against every `openspec/changes/*/specs/**/spec.md`, including the three siblings' drafts).

## Risks / Trade-offs

- **Safari and SVG filters on HTML content.** The browser tests in CI prove Chromium only. Task 5.9 runs the new browser test once locally under Playwright's WebKit and Firefox, and task 5.8 checks Safari and Firefox by eye. WebKit bug 325131 can rasterize an SVG filter's output at 1x, so a tinted symbol may look soft on a Retina screen; task 5.8 records whether it does, and the owner decides whether that is acceptable. If one shows the symbol untinted, the filter reference is being ignored and the page still works; the builder records it and the owner decides whether to accept it. If one shows no symbol or a solid square, the builder stops and reports it with a screenshot.
- **Rarity by colour alone (WCAG 1.4.1).** Rarity is shown by colour alone: neither app shows rarity as text in these rows, and VoiceOver and screen readers do not hear it. The rare and mythic tints sit close in lightness (1.06 to 1.13:1 against each other), so a reader with red-green colour blindness may not tell them apart. The owner chose the coloured-symbol style knowing it is a colour cue; rarity as text or read aloud would be a separate change.
- **The rare tint differs from the sample**, `#9c7b2e` against the sample's `#a88533`, to reach 3:1. The simulator and browser screenshots (tasks 4.5 and 5.8) let the owner see it.
- **Many tiny filters on a long print list.** Each tinted badge carries its own zero-size `<svg>`. Lightning Bolt's list in the fixture has about two dozen; the cost is a few hundred bytes of markup each, with no request.
- **A new `SetSymbol` caller in a sibling** fails to compile until it passes the rarity; that is intended (Coordination).

## Review Focus

- **Owner's choices.** System font at semibold on the phone only; the web's headings untouched; colour on the symbol, not a ring; common, special, and bonus plain.
- **Contrast.** Each tint at 3:1 or more on `--set-badge-bg` in every palette block, enforced by `palette.test.ts`; the code fallback still in the badge text colour.
- **No new network or policy surface on the web.** The same `<img>`, link, and attributes; no `mask-image`, `fetch`, or `innerHTML`; no CSP change; the badge still `aria-hidden`; unique filter ids.
- **Generated files** come only from `node scripts/ios/design-tokens.mjs`.
- **Dynamic Type** still scales every heading and title.
- **The write set** names every path the tasks touch.

## Assumptions

- Scryfall's set symbols stay single-colour shapes on a transparent background, so filling their shape with one colour keeps them recognisable (the phone already draws them as single-colour templates).
- Vue 3.5's `useId()` gives a value unique within the app, as `AccountMenu.vue` already relies on.

## Open Questions For The Owner

None. The owner chose the font and the rarity style on 12/17/2026; the final tint values follow the sample except where contrast required a change (Decision 4).

## Owner Approval

The Repository Owner approved the plan on 12/17/2026 on the plans page `phone-feedback-plans` (version 4), together with the other three phone feedback changes. The owner chose to commit the plans now and build later, so the build waited. It started on 12/23/2026, when the owner approved merging `improve-ios-card-detail` on a request that named this change as the next to start.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/17/2026) | Independent general-purpose subagent | None. Minor (7): the browser test could screenshot a badge before its image loads; the large title's font was not compared with a system font of the same size and weight; the phone pixel test counted anti-aliased edges; Safari's 1x filter rasterizing (WebKit bug 325131), the filter's place in the markup, and no WebKit or Firefox run of the new test; WCAG 1.4.1 and rare against mythic for red-green colour blindness unnamed; the web spec's "requested once" and the featured badge's and form badge's colour unproven; task 6.1 against the guide's no-token-names rule and the banned term `Phoenix` | All applied: task 5.5 waits for each image to load; task 3.1 compares the large title with `UIFont.systemFont(ofSize:weight: .semibold)` and keeps the serif check; task 4.4 compares opaque pixels only; task 5.8 records Retina sharpness, the markup puts the `<svg>` first, and task 5.9 runs the test once under WebKit and Firefox; Risks names WCAG 1.4.1 and the rare and mythic lightness; the spec says the symbol is requested only from its `icon_svg_uri` and that the featured and form badges' colour is proven on print rows; task 6.1 keeps the guide's rule and leaves out the banned term. **No further material findings** |
| Group 2 (12/23/2026) | Independent general-purpose subagent, T1 | None | None. **Closed: no further material findings** |
| Group 3 (12/23/2026) | Independent general-purpose subagent, T1 | The title test would pass for a title that never scales with the text size | `titleFont(_:compatibleWith:)` takes the traits, and `navigationTitlesGrowWithTheTextSize` checks both titles at the default and largest sizes; the inline title's size is checked. Minor (1): the file header now names the change its Decision 10 belongs to. Confirmed. **Closed: no further material findings** |
| Group 4 (12/23/2026) | Independent general-purpose subagent, T1 | None. Minor (2): no test held the code fallback to the badge's text colour; a comment gave a weak reason for ignoring edge pixels | Both applied. **Closed: no further material findings** |
| Group 5 (12/23/2026) | Two independent general-purpose subagents, T2 (correctness, security, and reach; tests and spec fidelity) | None. Minor (6): a filter that filled its whole box, a dark run that never went dark, a second non-image request, and a late layout shift would each pass or upset the browser test; no test changed a mounted badge's print; the spec delta described the change rather than the behavior | All applied. **Closed: no further material findings** |
| Group 6 (12/23/2026) | Independent general-purpose subagent, T1 | None. Minor (4): the guide called the tint an extra cue where it is the only one; a date format; a misplaced "instead"; the deck canvas missing from Known Gaps | All applied. **Closed: no further material findings** |
| Whole change (12/23/2026) | Two independent general-purpose subagents, T2 (correctness, integration, and security; spec fidelity, tests, and evidence, with `openspec-verify-change`'s checks) | None. Minor (3): Firefox and macOS Safari unchecked, which needs the owner's explicit acceptance; new Swift comments in British spelling; an out-of-date approval note and a missing interface line | The last two applied; the first is the owner's to decide. **Closed: no further material findings** |

## Build Record

The builder records here: each group's test counts, the generator's output, the simulator and browser screenshots (kept outside the repository), any fixture row swapped in the browser test, and the acceptance results.

### Group 2: Rarity Palette Tokens (12/23/2026)

- **Failing first:** 9 cases of `palette.test.ts`, 3 of `design-tokens.test.mjs`, and 6 issues in `DesignTokensTests` against an app built before the colour sets existed.
- **Generator:** `node scripts/ios/design-tokens.mjs` wrote `rarityUncommon.colorset`, `rarityRare.colorset`, `rarityMythic.colorset`, and three members in `DesignTokens.generated.swift`; `--check` passes.
- **`pnpm validate`:** passed in 11m17s, `pnpm test:scripts` included.
- **`pnpm ios:test`, iPhone 18 Pro Max simulator:** 681 of 682 passed while `pnpm validate` ran beside it. The one failure, `aPrintsCountIsNothingUntilTheIndexLoadsThenItsCount`, was a 5-second wait that ran out under that load and has nothing to do with colours. Rerun alone on the same build, the whole `GrimoireTests` bundle passed (217 tests), and that test's suite passed three more times. Later groups do not run the two side by side.
- **Simulators:** another session uses the iPhone 17, so this change's runs and screenshots use the iPhone 18 Pro Max and iPhone 17e simulators instead.

### Group 3: Phone Headings In The System Font (12/23/2026)

- **Failing first:** 11 issues in `DesignTokensTests` (navigation titles and type mapping) against the serif fonts. The added `navigationTitlesGrowWithTheTextSize` fails for both titles when `UIFontMetrics` is removed.
- **iPhone tests:** all 683 tests of the test plan passed, from one build split across three simulators to finish sooner: iPhone 18 Pro Max (654: the unit and package tests, `CardDetailTests`, `QuickAddTests`), iPhone 18 Pro (18), and iPhone 17e (11). The whole-change acceptance runs `pnpm ios:test` itself.
- **Serif left in `src/ios`:** only the comparison values in `DesignTokensTests.swift`.
- **Screenshots** (iPhone 18 Pro Max simulator, light and dark, kept outside the repository): Search's large title and Lightning Bolt's card detail, whose screen title and card name are in the system font at semibold weight.

### Group 4: Phone Set Symbols Tinted By Rarity (12/23/2026)

- **Failing first,** against a `SetSymbol` that takes the rarity and ignores it: 4 issues in `SymbolViewsTests` and 6 in `SymbolImagesTests` (three tints, light and dark). The review's added fallback check fails in both appearances when the tint is put on the whole badge.
- **iPhone tests:** all 685 tests passed, split across the same three simulators as group 3 (656, 18, and 11), `SymbolsAndPrintsTests` among them. The fallback check was added to a test after that run; the whole `GrimoireTests` bundle then passed again (220 tests).
- **Screenshots** (iPhone 18 Pro Max simulator, light and dark, kept outside the repository): Lightning Bolt's print list with TLE #32 (mythic, orange-red), PW26 #5 and SLD #2579 (rare, gold), MSC #806 (uncommon, silver), and SLD #IFIYW-2 (common, plain); and Choose Printing with rare, uncommon, and common rows. The accessibility tree of both screens names no set symbol.

### Group 5: Web Set Badges Tinted By Rarity (12/23/2026)

- **Failing first:** 7 unit tests in `SetBadge.test.ts`, `presentation.test.ts`, and `formState.test.ts`. The browser test failed in both projects and both themes ("TLE #32: drawn 0 0 0, expected 209 84 28") against the markup without its flood rules. The review's edge check fails when the filter's two steps are swapped, which draws a solid square.
- **Checks:** `pnpm run frontend:check` passed (2,430 unit tests). `pnpm validate` passed in 10m14s, `set-badge-rarity.e2e.ts` in both projects included. The review's changes after that run touch only tests and the spec delta; the changed unit tests (23), type check, lint, and the browser test (6 of 6) passed again.
- **WebKit** (Playwright's WebKit 26.0, one-off config, not committed): the browser test's 6 cases passed at 1440 pixels and at 390 pixels with a 2x scale. The one-off run ignored one page error, "ResizeObserver loop completed with undelivered notifications", which comes from `AppShell.vue`'s existing header and bar observers and failed the shared error guard in all 6 cases.
- **Safari** (iOS 27.2 simulator, `grimoire-validate` stack with the real catalog, light and dark): the featured TLE #32 is orange-red, STA #42 and #105 and the Secret Lair rows gold, CLU and FDC silver, and M10, M11, 4ED, and SLD #IFIYW-2 black. The symbols are sharp at 3x. Chromium and WebKit at 2x on the same stack look the same. macOS Safari itself was not opened.
- **Firefox: not checked.** Playwright's Firefox 146.0.1 installs but hangs at launch on macOS 27.2, headless, with a window, and through `open`, so tasks 5.8 and 5.9 stay open for it.
- **Screenshots** are kept outside the repository.

### Group 6: Documents (12/23/2026)

- `pnpm run check:docs`, `pnpm run check:openspec`, `pnpm check:naming`, and `designSystemGuide.test.ts` (77 tests) passed.

### Whole Change (12/23/2026)

`main` had not moved since the branch started, so there was nothing to merge in.

- `pnpm ios:test` (iPhone 18 Pro Max simulator): all 685 tests passed in one run, at 59fc0ab9. The commit after it changes comments, one test helper's name, and this plan; the whole `GrimoireTests` bundle (220 tests) then passed again.
- `pnpm validate`, `pnpm test:scripts` included, passed in 10m02s at bed917a1.
- `pnpm check:naming`, `pnpm check:write-set`, `openspec validate refresh-look-and-feel --strict`, and `git diff --check main...HEAD` passed.
- **Owner decision (12/23/2026):** merge with the website's tint unchecked in Firefox and in Safari on macOS.
- **Phone check (task 7.3, 12/23/2026).** A Debug build of `main` at 42180574 was installed on the owner's iPhone 15 Pro. The owner checked the installed `main` build on 12/23/2026: "undo works, all the changes are there it seems", with no single item called out. They confirmed their collection was kept. The website's catalog detail was not part of that check. Further design wishes go to a later change.
