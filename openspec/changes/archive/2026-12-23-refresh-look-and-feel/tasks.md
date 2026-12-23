Status: approved by the owner 12/17/2026 (plans page version 4); built, reviewed, and merged into `main` 12/23/2026; archived; checked by the owner on their phone 12/23/2026.

Rules for every group:
- Every path, name, value, and signature is in the design's Global Constraints and Interfaces. A builder who needs one the design does not give, or finds the code differs from the design's Context, stops and reports it.
- Write the failing test first in every task that names one, and run it to see it fail.
- App paths are under `src/ios/`; web paths are under `src/frontend/`.
- Never hand-edit `DesignTokens.generated.swift` or a colour set; only `node scripts/ios/design-tokens.mjs` writes them.
- Tests run only in disposable databases and the `grimoire-validate` stack. Never `grimoire-app`.
- Before each commit: `pnpm check:naming`, `pnpm check:write-set`, and the group's own checks (`pnpm ios:test` for groups 2 to 4, `pnpm test:scripts` for group 2, `pnpm validate` for groups 2 and 5, `pnpm run check:docs` for group 6). Commit the group's code, evidence, and ticked tasks together, unsigned.
- Groups 2 to 6 are built in order by one contributor on `change/refresh-look-and-feel/a` (design, Decision 10). Each group has an independent review at its tier before the next starts.

Review tiers: group 2 T1 (palette tokens and generated files); group 3 T1 (fonts); group 4 T1 (a view and two call sites); group 5 T2 (a shared web component on several pages, inline SVG, a browser test); group 6 T1 (documents); group 7 (whole change) T2.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate refresh-look-and-feel --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks the decisions against the owner's choices (design, Context), the spec deltas against `openspec/specs/ios-application/spec.md` and `openspec/specs/vue-frontend-application/spec.md`, the tint values and ratios against `palette.test.ts`'s formula, the web markup against `SetBadge.vue` and the shell's Content Security Policy, and the write set against every path these tasks name
- [x] 1.3 The Repository Owner approves the plan; record the date in the design's Owner Approval
- [x] 1.4 Land this change on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim refresh-look-and-feel`, and cut `change/refresh-look-and-feel/a` in its own worktree

## 2. Rarity Palette Tokens

Review tier: T1. Produces `--rarity-uncommon`, `--rarity-rare`, `--rarity-mythic` and their colour sets.

- [x] 2.1 `src/app/palette.test.ts`, failing first: a `symbolPairs` list, `rarity-uncommon`, `rarity-rare`, and `rarity-mythic` each against `set-badge-bg`, held to 3:1 in the light and dark palettes; and a structure case that `set-badge-bg` and the three rarity tokens have one value across the light, dark (system), and dark blocks, naming the token that differs
- [x] 2.2 `src/app/styles.css`: add the three tokens after `--set-badge-text` in all three palette blocks with the values of Global Constraints, "Rarity Tints"; 2.1 passes
- [x] 2.3 `scripts/ios/design-tokens.test.mjs`, failing first: add `rarityUncommon`, `rarityRare`, `rarityMythic` after `setBadgeText` in `PALETTE`; then run `node scripts/ios/design-tokens.mjs`, which writes the three colour sets under `Grimoire/Resources/Assets.xcassets/Grimoire/` and the three members in `Grimoire/Design/DesignTokens.generated.swift`; `pnpm test:scripts` passes
- [x] 2.4 `GrimoireTests/DesignTokensTests.swift`, failing first against an app built before 2.3: add the three names to `paletteNames`, and a test `rarityTintsAreTheSameInEveryAppearanceAndStandOutOnTheSetBadge`: each of `rarityUncommon`, `rarityRare`, `rarityMythic` resolves to the same `#rrggbb` in light and dark, equal to the table's value, and reaches 3:1 against `setBadgeBg` by the WCAG formula
- [x] 2.5 Evidence: `pnpm test:scripts`, `pnpm ios:test`, and `pnpm validate` pass; record counts and the generator's output in the Build Record

## 3. Phone Headings In The System Font

Review tier: T1. Changes `Typography.swift`.

- [x] 3.1 `GrimoireTests/DesignTokensTests.swift`, failing first: `typeFollowsTheTypeMapping` expects `Font.typeTitle == .system(.largeTitle, design: .default, weight: .semibold)` and `Font.typeHeading == .system(.title2, design: .default, weight: .semibold)`, and that neither equals its old serif value; `navigationTitlesUseTheSystemSerifAtMediumWeight` becomes `navigationTitlesUseTheSystemFontAtSemiboldWeight`: after `NavigationTitleStyle.apply()`, the large and inline title fonts' `familyName` equals `UIFont.systemFont(ofSize: 17).familyName` and differs from the system serif's, their weight trait is `UIFont.Weight.semibold` (within 0.01), the large title's point size equals `UIFont.preferredFont(forTextStyle: .largeTitle).pointSize`, and the large title's `fontName` equals that of `UIFont.systemFont(ofSize: <its point size>, weight: .semibold)`, so it is the system font at that size and weight and not the serif
- [x] 3.2 `Grimoire/Design/Typography.swift`: the two fonts and `NavigationTitleStyle` per Global Constraints, "Type Mapping Changes"; the file's comments say headings use the system font at semibold weight on the owner's choice (this change, Decision 1) and no longer mention the serif; 3.1 passes
- [x] 3.3 Evidence: `pnpm ios:test` passes; `grep -rn "design: .serif\|withDesign(.serif)" src/ios` finds only the test's comparison values; record counts and iPhone 17 simulator screenshots (light and dark) of Search's large title and Lightning Bolt's card detail in the Build Record

## 4. Phone Set Symbols Tinted By Rarity

Review tier: T1. Consumes group 2. Changes `SetSymbol`.

- [x] 4.1 `GrimoireTests/Components/Symbols/SymbolViewsTests.swift`, failing first: `SetSymbol.tint(rarity:)` gives `Color.grimoire.rarityUncommon` for `uncommon`, `rarityRare` for `rare` and `RARE`, `rarityMythic` for `mythic`, and `setBadgeText` for `common`, `special`, `bonus`, `""`, `epic`, and nil
- [x] 4.2 `Grimoire/Components/Symbols/SetSymbol.swift`: `init(setCode:table:rarity:)` with no default, `static func tint(rarity:)` (lower-cased with `TextCase.lower`), the image drawn in `.foregroundStyle(Self.tint(rarity: rarity))`, the code fallback in `setBadgeText`; the header comment names this change's Decision 5; 4.1 passes
- [x] 4.3 Pass `rarity: print.base.rarity` at the `SetSymbol` call in `Grimoire/Search/CardDetailView.swift` (card detail's print rows) and in `Grimoire/Collection/ChoosePrintingSheet.swift`; change nothing else in either file
- [x] 4.4 `GrimoireTests/SymbolImagesTests.swift`, a test `aSetSymbolDrawsInItsRarityTint`, failing first against a `SetSymbol` that ignores the rarity: over the bundled catalog's table, render `SetSymbol(setCode: "m10", table:, rarity:)` with `ImageRenderer` at scale 3 under `.environment(\.colorScheme, .light)` and `.dark`; only fully opaque pixels (alpha 255) are compared, so anti-aliased edges blended with the badge do not count; for `uncommon`, `rare`, and `mythic` at least one such pixel is within 3/255 per channel of that tint resolved in the same appearance; for `common` and nil at least one such pixel is within 3/255 of `setBadgeText`, and none matches any of the three tints
- [x] 4.5 Evidence: `pnpm ios:test` passes, and the existing `SymbolsAndPrintsTests` still find no set symbol as an accessibility element; record counts and iPhone 17 simulator screenshots, light and dark, of a card detail print list showing a mythic, a rare, an uncommon, and a common row, and of Choose Printing, in the Build Record (name the card used)

## 5. Web Set Badges Tinted By Rarity

Review tier: T2. Consumes group 2. Changes `SetBadge.vue` and its callers.

- [x] 5.1 `src/shared/cards/presentation.test.ts`, failing first, then `src/shared/cards/presentation.ts`: `setSymbolTint` gives `uncommon`, `rare`, and `mythic` for those values in any case, and `null` for `common`, `special`, `bonus`, `''`, `epic`, `null`, and `undefined`
- [x] 5.2 `src/shared/cards/SetBadge.test.ts`, failing first, rendering `SetBadge` with `@testing-library/vue` as the other component tests do: with an `https://svgs.scryfall.io/sets/m10.svg` icon and `rarity: 'mythic'`, the badge has `data-rarity="mythic"` and `aria-hidden="true"`, holds one `filter` element whose id starts with `set-badge-tint-` and matches `^[A-Za-z0-9_-]+$`, with an `feFlood` and an `feComposite` (`in2="SourceAlpha"`, `operator="in"`), and the `img`'s inline `filter` names that id; two mythic badges rendered together have different ids; with `rarity: 'common'`, `null`, or no `rarity` prop, there is no `data-rarity`, no `svg`, and no inline style on the `img`; with no icon and `rarity: 'mythic'`, the code fallback shows and there is no `data-rarity` or `svg`. Then `src/shared/cards/SetBadge.vue` per Global Constraints, "Web Markup"; the test passes
- [x] 5.3 `src/features/collection/formState.test.ts`, failing first: `summaryFromCatalogPrint` copies the catalog print's `rarity`, and `summaryFromItem` gives `rarity: null`. Then `src/features/collection/formState.ts` adds `rarity` to `PrintSummary` and both builders, and `src/features/collection/addOne.test.ts`'s `PrintSummary` literal gains `rarity: null`
- [x] 5.4 Pass the rarity: `src/features/catalog/CatalogPrintRow.vue` `:rarity="print.rarity"`, `src/features/catalog/CatalogDetailView.vue` `:rarity="shownPrint.rarity"`, `src/features/collection/CollectionCardForm.vue` `:rarity="print.rarity"`; change nothing else in those files
- [x] 5.5 `e2e/set-badge-rarity.e2e.ts`, failing first against 5.2's markup without its scoped flood rules: per Global Constraints, "Browser Test Values", scroll each listed row's set badge `img` into view, wait until it has finished loading (`complete` true and `naturalWidth` above 0, read with `expect.poll`), then screenshot it with `locator.screenshot()`, decode the PNG in the page (`createImageBitmap` on a `Blob`, then a canvas's `getImageData`), and compare the centre pixel; also open TLE #32's print page and its add-to-collection dialog with the Add this print button, as `accessibility-matrix.e2e.ts` opens it, and check the featured badge and the form's badge each carry `data-rarity="mythic"`. The `requestGuard` fixture's blocked list stays empty, so no request other than the fixture image hosts is made
- [x] 5.6 `pnpm run frontend:check` passes, including the foundations and palette checks over the new scoped styles
- [x] 5.7 Evidence: `pnpm validate` passes, its browser tests in both projects (`mobile-390`, `desktop-1440`) included; record counts in the Build Record
- [x] 5.8 On a Mac, with the branch's app on the `grimoire-validate` stack and its real catalog (`--profile validate`), open Lightning Bolt's catalog detail in Safari and in Firefox, light and dark theme, where the real `svgs.scryfall.io` icons load, and confirm the mythic, rare, and uncommon rows' symbols show their tints and a common row's shows black; record whether Safari draws the tinted symbols sharp at Retina scale or blurred (WebKit bug 325131 can rasterize an SVG filter's output at 1x), and record screenshots (kept outside the repository) in the Build Record. An untinted symbol in a browser is recorded for the owner; a missing symbol or a solid square stops the group (design, Risks) **Accepted by the owner on 12/23/2026 without Firefox and macOS Safari; Safari was checked in the iOS simulator**

- [x] 5.9 Once, locally and not in CI: run `e2e/set-badge-rarity.e2e.ts` under Playwright's WebKit and Firefox browsers (a one-off `--project` override or a temporary config in the scratch folder, never committed), and record the results in the Build Record; a failure is handled as task 5.8 says **Accepted by the owner on 12/23/2026 without Firefox, whose Playwright build hangs at launch on macOS 27.2; WebKit passed**

## 6. Documents

Review tier: T1.

- [x] 6.1 `docs/design/design-system.md`: the Visual Direction's Palette bullet, which keeps its rule that the guide does not repeat token names or values, gains one sentence that the set badge's background and its rarity tints keep one value in every block and that `palette.test.ts` holds the tints to 3:1 on the badge (naming no token); its Type bullet adds that the iPhone app sets display headings in the system font instead (iPhone Mapping); the iPhone Mapping Type table's `Font.typeTitle` and `Font.typeHeading` rows take the new values, and the sentence under it says display headings, card names set as headings, and navigation titles use the system font at semibold weight by the owner's choice of 12/17/2026, while the web keeps `--font-serif`; a new `### Set Symbols` section under Component Conventions, after Badges, describes the badge (size, background, border, decorative), the rarity tints and which rarities stay plain on each platform, the web's in-badge SVG filter and why it needs no CORS or policy change, the phone's `SetSymbol.tint(rarity:)`, and that the deck canvas's badge is not tinted yet; the new Set Symbols section is the one place the guide names the three rarity tokens. The guide never names the old app the ring style came from (`Phoenix` is a banned term in `scripts/naming/terms.json`); it says only that rarity is shown by the symbol's colour
- [x] 6.2 Evidence: `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm check:naming` pass

## 7. Evidence, Review, And Merge

Review tier: T2 (whole change).

- [x] 7.1 With the current `main` merged in: `pnpm validate`, `pnpm test:scripts`, `pnpm ios:test`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm exec openspec validate refresh-look-and-feel --strict`, and `git diff --check main...HEAD` pass; record them in the Build Record
- [x] 7.2 Independent whole-change review at T2 until no material findings remain, recorded in the design's Review Record; the reviewer checks the Review Focus and runs `openspec-verify-change`'s checks (every task done, each requirement and scenario met by the code, the design followed)
- [x] 7.3 With the owner's approval, merge into `main`, archive with spec sync, and ask the owner to check a `main` build on the phone (headings, and a print list with mythic, rare, uncommon, and common rows) and the website's catalog detail; record the result in the Build Record, and hand the deck canvas's one-attribute follow-up to `deck-builder-loop` or a later change (design, Coordination) **Result:** The owner checked the installed `main` build on 12/23/2026: "undo works, all the changes are there it seems", with no single item called out; the website's catalog detail was not part of that check. `DeckCanvas.vue`'s one-attribute follow-up was handed to the coordinating session for `deck-builder-loop`.
