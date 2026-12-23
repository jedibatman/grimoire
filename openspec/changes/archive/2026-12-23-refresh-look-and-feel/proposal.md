## Why

On 12/17/2026 the owner checked the phone app and split the feedback into four changes; this is the look-and-feel one. Two things bothered them:

1. **The heading font.** The phone sets display headings, card names, and screen titles in the system serif (New York). In the owner's words: "it looks too much like times new roman ... I dont like the one that is used for the card names. I can see value in having more than one font".
2. **Rarity.** A set symbol looks the same for every print. The old Phoenix app showed rarity with a coloured ring around the set icon (`rarity_ring_classes`, Git history `f416f4c7`).

On a second decisions page (12/17/2026), after simulator screenshots of five heading fonts and two rarity styles, the owner chose "B. SF (System Font)" for the phone's headings and "1. Colored Symbol" for rarity, on the phone and the website.

**Status: approved by the owner 12/17/2026 (plans page version 4); built, reviewed, and merged into `main` 12/23/2026; archived; the owner's phone and website check (task 7.3) is open.**

## What Changes

- **Phone headings.** `Font.typeTitle`, `Font.typeHeading`, and the navigation bar's large and inline titles move from the system serif at medium weight to the system font at semibold weight, still scaled by Dynamic Type. Card names, section headings, and screen titles change with them. The website keeps its Georgia headings.
- **Rarity tint tokens.** Three new palette tokens, `--rarity-uncommon` (silver, `#6b7887`), `--rarity-rare` (gold, `#9c7b2e`), and `--rarity-mythic` (orange-red, `#d1541c`), with the same value in all three palette blocks, because the set badge they sit on is the same light colour in every theme. The palette test holds each to at least 3:1 against `--set-badge-bg`. The phone's colour sets are generated from them as today.
- **Tinted set symbols on the phone.** `SetSymbol` takes the print's rarity and draws the symbol in the uncommon, rare, or mythic tint; common, special, bonus, and unknown rarities stay in the badge's text colour. Card detail's print rows and Choose Printing pass each print's rarity.
- **Tinted set symbols on the website.** `SetBadge` takes an optional rarity and tints the symbol with an SVG colour filter defined inside the badge, applied to the same `<img>` from `svgs.scryfall.io`. There is no new request, host, or Content Security Policy change. Catalog print rows, the catalog detail's featured print, and the collection card form pass the print's rarity. A browser that cannot apply the filter shows the symbol as it does today.
- **Docs.** The design system guide's type rules, iPhone Mapping, and a new Set Symbols convention.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: changes "Design System On The Phone" (headings in the system font) and "Card And Set Symbols On The Phone" (set symbols tinted by rarity).
- `vue-frontend-application`: adds "Set Symbol Rarity Tint".

## Impact

- **Phone:** `Design/Typography.swift`, `Components/Symbols/SetSymbol.swift`, the generated tokens and three new colour sets, one argument at each of the two `SetSymbol` callers (`Search/CardDetailView.swift` and `Collection/ChoosePrintingSheet.swift`, both shared with sibling changes), and tests.
- **Website:** `src/frontend/src/app/styles.css` (three tokens in each palette block), `shared/cards/SetBadge.vue` and `presentation.ts`, the three callers, the collection form's print summary, unit tests, and one new browser test.
- **Docs:** `docs/design/design-system.md`.
- **Unchanged:** the API and its generated contracts (`rarity` is already in every print the callers read), the Content Security Policy, the bundled symbol images and their lock, the deck canvas's set badge (owned by `deck-builder-loop`; see the design's Coordination), the web's headings, usage events, `user.sqlite`, and the `grimoire-app` project.
- **Dependencies:** none.
