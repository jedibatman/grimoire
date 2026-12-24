# Design System

TL;DR: Grimoire's interface is hand-written CSS on native HTML controls: a parchment-and-gold palette, serif display headings over a system sans body, and very little motion. Every colour is a palette token and every type, spacing, radius, shadow, motion, layer, and focus value is a foundation token, both defined in `src/frontend/src/app/styles.css` and enforced by frontend tests. This guide lists the tokens, describes the conventions the app follows today, states the copy rules the owner chose, and ends with the places the app does not follow it yet.

This guide is guidance. Where a rule is enforced, the [`frontend-design-system` spec](../../openspec/specs/frontend-design-system/spec.md) governs, and the accessibility and layout baseline is the [Accessible Responsive Baseline](../../openspec/specs/vue-frontend-application/spec.md#requirement-accessible-responsive-baseline) requirement. The choices behind the guide are in decision records [0007](../decisions/0007-frontend-design-system.md) and [0008](../decisions/0008-interface-copy-conventions.md).

## Principles

- **The cards are the content.** Surfaces, borders, and type stay quiet so card art, names, and numbers carry the page.
- **One source for each value.** A colour, size, or gap is named once as a token and read everywhere else. A new literal is a sign that a token is missing or the wrong one was reached for.
- **Native elements first.** Buttons, links, inputs, radio groups, `dialog`, `details`, and `table` do the work. Styles dress them; scripts do not replace them.
- **Phone and keyboard are first-class.** Every screen works at 390 pixels wide and by keyboard alone, with a visible focus ring and focus that never gets lost.
- **Say what happened and what to do next.** A loading, empty, or problem state names the state in plain words and offers the next step.
- **Write the gaps down.** Where the app falls short of this guide, [Known Gaps](#known-gaps) says so.

## Visual Direction

- **Palette.** The light palette is warm parchment surfaces with a dark gold accent. The dark palette is deep aubergine surfaces with a light gold accent. The colours live in the three marked palette blocks at the top of `src/frontend/src/app/styles.css` (light, dark for a dark system, dark by choice), and `src/frontend/src/app/palette.test.ts` holds them to contrast limits and keeps literal colours out of every other style. The set badge's background and its rarity tints keep one value in every block, and `palette.test.ts` holds the tints to 3:1 on the badge. Read the blocks for the token names and values; this guide does not repeat them.
- **Colour scheme.** Light is the default, a dark system preference switches to dark, and the theme control (System, Light, Dark) overrides both through the `data-theme` attribute. The control is in the account menu for a signed-in user and in the header for a signed-out visitor.
- **Type.** `h1` and `h2` are set in the serif family (`--font-serif`) at the display weight; the iPhone app uses the system font for its display headings instead (see [iPhone Mapping](#iphone-mapping)). Everything else, including `h3`, body text, and controls, uses the reader's system interface font (`--font-sans`). Pasted lists use `--font-mono`. The app loads no font file.
- **Surfaces.** Panels are flat: a one-pixel border in `--border`, a `--radius-lg` corner, and a surface colour. Shadow is kept for things that float: dialogs and the introduction and sign-in panel (`.content-panel`) take `--elevation-overlay`, and menus take `--elevation-popover`.
- **Status colour.** Notices, warnings, and problem panels carry a stripe of `--stripe-width` on their leading edge in the accent or a status colour.
- **Controls.** Controls are the browser's own, restyled: a `--control-border` border, a `--radius-sm` corner, and the sunken surface for entry controls. Checkboxes and radio buttons keep their native shape and are tinted from the palette: `--accent` by default, and `--text-strong` for the radios inside segmented controls.
- **App icon.** The owner's Grimoire emblem, a gold-trimmed book ringed by five coloured gems, is the app's icon and its brand mark. The sizes live in `src/frontend/src/assets/brand/`: `grimoire-emblem-32.png` (tab), `grimoire-emblem-180.png` (Apple touch icon), `grimoire-emblem.png` (192 pixels: icon, manifest, and the header mark), `grimoire-emblem-320.png` (signed-out home image), and `grimoire-emblem-512.png` (manifest). They are made from the owner's 1024-pixel source, which is kept outside the repository; the archived `add-app-icons` change has the commands. The iPhone app's icon is `src/ios/Grimoire/Resources/Assets.xcassets/AppIcon.appiconset/grimoire-emblem-1024.png`, one opaque 1024-pixel image from which iOS derives every size and look, and its About screen's brand mark is `src/ios/Grimoire/Resources/Assets.xcassets/BrandMark.imageset/grimoire-emblem-240.png`. Both are made from the same source; the `add-ios-app-foundation` change's design has the commands.
- **Motion.** There is one duration (`--duration-fast`) and one easing (`--ease-standard`). The app has six transitions: the skip link sliding in, four result lists fading while they refresh, and an action notice fading in and out. None runs for a reader who asks for reduced motion.

## Foundations

The foundation tokens are defined once, in the block marked `/* foundations */` in `src/frontend/src/app/styles.css`, and are the same in both colour schemes. The tables below list every token exactly once with the value the block gives it; `src/frontend/src/app/designSystemGuide.test.ts` fails when a table and the block differ.

Type size tokens use the `--type-` prefix so they are not mistaken for the palette's `--text` colours.

### Font Families

| Token | Value | Role |
| --- | --- | --- |
| `--font-sans` | `ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif` | Body text and controls |
| `--font-serif` | `Georgia, "Times New Roman", serif` | Display headings (`h1`, `h2`) |
| `--font-mono` | `ui-monospace, SFMono-Regular, Menlo, Consolas, monospace` | Pasted lists |

### Type Sizes

| Token | Value | Role |
| --- | --- | --- |
| `--type-micro` | `0.6rem` | Glyph-sized text inside set badges and mana symbols |
| `--type-xs` | `0.75rem` | Uppercase labels and tags |
| `--type-sm` | `0.875rem` | Meta text, badges, hints, and table heads |
| `--type-base` | `1rem` | Body text |
| `--type-md` | `1.1rem` | Card headings, `h3`, and the brand name |
| `--type-lg` | `1.25rem` | Row titles and small stat values |
| `--type-xl` | `1.4rem` | Panel headings |
| `--type-stat` | `1.9rem` | Stat values |
| `--type-lede` | `clamp(1rem, 2vw, 1.15rem)` | Page lede |
| `--type-heading` | `clamp(1.35rem, 3vw, 1.75rem)` | `h2` |
| `--type-title` | `clamp(2.1rem, 6vw, 3.5rem)` | Page title |
| `--type-hero` | `clamp(2.35rem, 7vw, 4.75rem)` | Home and account panel title |

### Font Weights

| Token | Value | Role |
| --- | --- | --- |
| `--weight-regular` | `400` | Resets |
| `--weight-display` | `500` | Serif headings |
| `--weight-semibold` | `600` | A few semibold labels |
| `--weight-label` | `650` | Labels and definition values |
| `--weight-strong` | `700` | Strong text, buttons, and sans headings |

### Line Heights

| Token | Value | Role |
| --- | --- | --- |
| `--leading-display` | `0.98` | Page titles |
| `--leading-snug` | `1.5` | Compact copy |
| `--leading-body` | `1.55` | Paragraphs |
| `--leading-relaxed` | `1.6` | Ledes and rules text |

### Letter Spacing

| Token | Value | Role |
| --- | --- | --- |
| `--tracking-tight` | `-0.035em` | Page titles |
| `--tracking-brand` | `0.02em` | Brand name |
| `--tracking-caps` | `0.08em` | Uppercase labels |
| `--tracking-eyebrow` | `0.12em` | Eyebrows |

### Spacing

| Token | Value | Role |
| --- | --- | --- |
| `--space-hair` | `0.125rem` | Badge block padding |
| `--space-xxs` | `0.25rem` | Hairline gaps |
| `--space-xs` | `0.375rem` | Label-to-control and icon gaps |
| `--space-sm` | `0.5rem` | Tight groups and chip gaps |
| `--space-md` | `0.75rem` | Default gap inside a component |
| `--space-lg` | `1rem` | Gap between cards, and card padding |
| `--space-xl` | `1.25rem` | Callout inline padding |
| `--space-xxl` | `1.5rem` | Block-to-block margin |
| `--space-section` | `2rem` | Section break |
| `--space-section-lg` | `2.5rem` | Large section break |

### Padding

| Token | Value | Role |
| --- | --- | --- |
| `--pad-panel` | `clamp(1rem, 3vw, 1.5rem)` | Panel padding |
| `--pad-overlay` | `clamp(1.25rem, 4vw, 2rem)` | Dialog and problem panel padding |
| `--pad-hero` | `clamp(1.5rem, 5vw, 3rem)` | Home and account panel padding |
| `--pad-page` | `clamp(2.5rem, 8vw, 6rem)` | Block padding of `main` |

### Radii

| Token | Value | Role |
| --- | --- | --- |
| `--radius-xs` | `0.35rem` | Tags and menu items |
| `--radius-sm` | `0.45rem` | Controls, notices, and thumbnails |
| `--radius-md` | `0.55rem` | Nested cards and segmented shells |
| `--radius-lg` | `0.75rem` | Panels and dialogs |
| `--radius-card` | `0.9rem` | Full-size card art |
| `--radius-pill` | `999px` | Pills |

### Elevation

| Token | Value | Role |
| --- | --- | --- |
| `--elevation-overlay` | `0 1.25rem 3.5rem var(--shadow)` | Dialogs and the hero panel |
| `--elevation-popover` | `0 0.75rem 2rem var(--shadow)` | Menus |

### Motion

| Token | Value | Role |
| --- | --- | --- |
| `--duration-fast` | `150ms` | Every transition |
| `--ease-standard` | `ease-out` | Every transition |

### Layers

| Token | Value | Role |
| --- | --- | --- |
| `--layer-header` | `10` | Sticky header, and the phone navigation bar |
| `--layer-popover` | `20` | Menus, and the account menu |
| `--layer-notice` | `50` | Action notices |
| `--layer-skip` | `100` | Skip link |

### Focus Ring And Stripe

| Token | Value | Role |
| --- | --- | --- |
| `--focus-width` | `0.2rem` | Focus ring width |
| `--focus-offset` | `0.2rem` | Focus ring offset on controls |
| `--focus-offset-region` | `0.5rem` | Focus ring offset on focusable regions |
| `--stripe-width` | `0.3rem` | Status stripe on notices and panels |

### Sizes

| Token | Value | Role |
| --- | --- | --- |
| `--content-width` | `70rem` | Page column |
| `--header-height` | `5rem` | Minimum header height |
| `--bottom-bar-height` | `3.5rem` | Minimum height of the phone navigation bar |
| `--width-form` | `46rem` | Forms and narrow panels |
| `--measure` | `60ch` | Prose width |
| `--control-height` | `2.75rem` | Minimum height of an interactive control |

### Breakpoints

| Token | Value | Role |
| --- | --- | --- |
| `--breakpoint-narrow` | `34rem` | At and below it the primary links are a bar at the bottom of the window, and a signed-out header is not sticky |
| `--breakpoint-compact` | `40rem` | Catalog detail's two-column layout starts |
| `--breakpoint-medium` | `48rem` | Most two-column layouts start |
| `--breakpoint-wide` | `60rem` | Catalog detail's three-column layout starts |
| `--breakpoint-xwide` | `75rem` | Engine coverage's three-column grid starts |

A breakpoint token cannot be read inside `@media`. The breakpoint tokens exist so the check and this guide share one source for the widths; see [Width Breakpoints](#width-breakpoints).

## iPhone Mapping

The iPhone app under `src/ios` reads the same tokens. `scripts/ios/design-tokens.mjs` reads the `palette: light` and `palette: dark` blocks and the foundations block of `src/frontend/src/app/styles.css`, and writes the app's colour sets and constants. With `--check` it writes nothing and fails when a committed file differs from what it would write; `scripts/ios/design-tokens.test.mjs` runs that check in `pnpm test:scripts`. After a palette or foundation token changes, run `node scripts/ios/design-tokens.mjs` and commit what it writes with the change.

- **Colours.** Every token of the light and dark palette blocks becomes a colour set `Grimoire/<camelName>` under `src/ios/Grimoire/Resources/Assets.xcassets/Grimoire/`, with the light value for the Any appearance and the dark value for Dark. Swift reads it as `Color.grimoire.<camelName>`, so `--surface-raised` is `Color.grimoire.surfaceRaised`. The generator accepts only `#rrggbb` and `rgb(r g b / a%)` values. Two colours exist only on the phone, for a scan screen that is not built yet, and have the same value in both appearances: `scanBoxTracking` (the dark palette's `--text`) and `scanBoxReady` (the dark palette's `--accent`). `accent` is the app's tint.
- **Constants.** Spacing, padding, radii, the stripe and focus widths, the control and bottom bar heights, and the elevations become `CGFloat` points in `src/ios/Grimoire/Design/DesignTokens.generated.swift`, in `Spacing`, `Padding`, `Radius`, `Size`, and `Elevation`:
  - A `rem` value is multiplied by 16 and rounded to the nearest whole point, halves up: `0.45rem` is 7 and `0.3rem` is 5.
  - A `clamp()` value, as the padding tokens use, takes its first bound.
  - A `px` value is taken as points, except `--radius-pill`, which is not generated: pills use `Capsule()`.
  - An elevation becomes a y offset and a radius of half its blur, drawn in `Color.grimoire.shadow`.
  - `--duration-fast` and `--ease-standard` become `Motion.fast`, `.easeOut(duration: 0.15)`.

  Font families, type sizes, weights, line heights, letter spacing, layers, and breakpoints are not generated.
- **Type.** Text uses Dynamic Type text styles, so the reader's text size setting applies everywhere. `src/ios/Grimoire/Design/Typography.swift` maps the type tokens by hand:

  | Swift | Style | Web |
  | --- | --- | --- |
  | `Font.typeTitle` | `.system(.largeTitle, design: .default, weight: .semibold)` | `--type-title`, `--type-hero` |
  | `Font.typeHeading` | `.system(.title2, design: .default, weight: .semibold)` | `--type-heading` |
  | `Font.typeStat` | `.system(.title, weight: .bold).monospacedDigit()` | `--type-stat` |
  | `Font.typeHeadline` | `.headline` | `--type-lg`, `--type-md` |
  | `Font.typeBody` | `.body` | `--type-base`, `--type-lede` |
  | `Font.typeSmall` | `.subheadline` | `--type-sm` |
  | `Font.typeCaption` | `.caption` | `--type-xs` |
  | `Font.typeMicro` | `.caption2` | `--type-micro` |

  Display headings, card names set as headings, and navigation titles use the system font at semibold weight, by the owner's choice of 2026-12-17; the web keeps `--font-serif` for its `h1` and `h2`. The app ships no font file.
- **Toasts.** The toast is the phone's action notice: one at a time, above the tab bar, with a sentence-case message and at most one action, such as Undo. A new toast replaces the one shown. A toast with an action stays until it is swiped away, replaced, or its screen goes away; one without an action leaves after 5 seconds. It slides up from the bottom, or fades under Reduce Motion, and VoiceOver announces its message. Every screen uses the one component, `ToastCenter` and `ToastHost` in `src/ios/Grimoire/Components/`.
- **Filled button.** `.buttonStyle(.filled)`, from `src/ios/Grimoire/Components/FilledButtonStyle.swift`, is the phone's `.button`: `onAccent` text on an `accent` capsule, which turns `accentStrong` while pressed, as the web's does on hover. A disabled one has `muted` text on the system's gray fill. Every filled button uses it rather than the system's `.borderedProminent`, whose white text is hard to read on the dark palette's gold. In a toolbar, its item hides the shared background, so iOS draws no glass around the fill.
- **Enlarged image.** The phone's one modal image: the card alone, centered over `backdrop`, with no panel and no title drawn, unlike the web's image dialog. A small Close button sits in the top corner. A tap anywhere outside the card and below the status bar, whose touches iOS keeps, the Close Enlarged Image button, VoiceOver's escape gesture, or Escape closes it. Pinch, drag, and double tap zoom the image inside the card's own frame, up to 4 times. The viewer fades in and out, and under Reduce Motion a double tap changes the zoom at once. Every screen uses the one component, `ImageViewer` and its `imageViewer(item:)` modifier in `src/ios/Grimoire/Search/`.
- **Appearance.** The app follows the system's light or dark setting and has no Appearance control. The scanner planned in the `add-ios-card-scanning` change always uses the dark appearance; that change's specs hold the rule.

## Allowed Literals And System Fonts

The foundations check holds two lists in `src/frontend/src/app/styleSources.ts`: `allowedLiterals` and `systemFonts`. The two tables below repeat them, and the guide test compares each table with its list.

### Allowed Literals

A governed property takes its values from tokens. Besides tokens, it may hold only the literals in its row and the literals of the first row. `<percentage>` stands for any percentage and `<property-name>` for any CSS property name. Math functions (`calc()`, `min()`, `max()`, `clamp()`) may combine tokens, percentages, and unitless factors; prefer a named token to a multiplied one.

| Governed Properties | Allowed Literals |
| --- | --- |
| Every governed property | `0` `inherit` `initial` `unset` `revert` |
| `font` | None |
| `line-height` | `normal` |
| `letter-spacing` | `normal` |
| `gap` | `normal` `1px` `-1px` `2px` `<percentage>` |
| `padding` | `<percentage>` |
| `margin` | `auto` `1px` `-1px` `2px` `<percentage>` |
| `border-radius` | `<percentage>` |
| `box-shadow` | `none` |
| `z-index` | None |
| `transition` | `none` `<property-name>` |
| `animation` | `none` |
| `outline` | `none` `solid` `dashed` `dotted` `currentColor` `1px` `-1px` `2px` |
| `border` | `none` `solid` `dashed` `dotted` `currentColor` `1px` `-1px` `2px` |

Each row names a group of properties: `font` covers the family, size, and weight properties; `gap` the row and column forms; `padding` and `margin` every side and logical form and their scroll forms; `border-radius` its corner forms; `transition` its duration and timing properties; `animation` its duration; `outline` its width and offset; and `border` the width part of every side and logical form. `font: inherit` is the only `font` shorthand in use. Layout sizes (`width`, `height`, their minimum and maximum forms, `inset`, grid templates, `flex-basis`, and transforms) are not governed.

### System Fonts

A font family token names only generic families, fonts the app's own styles load (none today), and these system fonts.

| System Font | Token |
| --- | --- |
| `-apple-system` | `--font-sans` |
| `BlinkMacSystemFont` | `--font-sans` |
| `Segoe UI` | `--font-sans` |
| `Georgia` | `--font-serif` |
| `Times New Roman` | `--font-serif` |
| `SFMono-Regular` | `--font-mono` |
| `Menlo` | `--font-mono` |
| `Consolas` | `--font-mono` |

## Width Breakpoints

The `frontend-design-system` spec governs these; this section summarises it.

- Layouts change only at the five breakpoint tokens.
- Write a width condition in range syntax against the token's `rem` value: `(width >= 48rem)`, `(width < 48rem)`, or `(width <= 34rem)`.
- Do not use `min-width`, `max-width`, pixel values, or an offset such as `59.99rem` in a width condition. A band between two breakpoints is `(width >= 40rem) and (width < 60rem)`.
- `prefers-color-scheme` and `prefers-reduced-motion` are not width conditions and are written as usual.
- Most styles are written for the narrow layout first, and a width condition adds columns.

## Layout

- **Page column.** `main` and the footer are centred in a column of `--content-width`, with a one-`rem` gutter on each side at narrow widths. The header's inline padding lines its content up with the same column. `main` takes `--pad-page` as block padding.
- **Header.** The header is at least `--header-height` tall (4.5rem at and below `--breakpoint-narrow`), and wraps onto more rows when its links do not fit. `src/frontend/src/app/AppShell.vue` measures its real height so that content focused by keyboard scrolls clear of it. For a signed-in user it is sticky at every width. For a signed-out visitor it is sticky above `--breakpoint-narrow`, and at and below it scrolls away with the page. See [Navigation](#navigation).
- **Page skeleton.** A routed view is one `section` (or `article` on the two card detail views) labelled by its `h1`. The view has exactly one `h1`, and it carries `tabindex="-1"` so focus can move to it. Many views put an `.eyebrow` line above the title and a `.lede` sentence below it. A list or detail view follows the header with a status line (see [State Panels](#state-panels)), then its content.
- **Panel padding.** A panel takes `--pad-panel`. A dialog or a problem panel takes `--pad-overlay`, except the image dialog, which takes `--pad-panel`. The introduction and sign-in panel (`.content-panel`) takes `--pad-hero`.
- **Measure.** Running prose is capped for reading: `--measure` for most copy inside panels, and a similar character width on the page lede. Forms and narrow panels are capped at `--width-form`.
- **Control height.** Buttons, entry controls, and selects are at least `--control-height` tall.
- **Two columns at the medium breakpoint.** Most views are one column below `--breakpoint-medium`. From it, list rows put their actions beside their content, and filter and summary grids go to two columns. Catalog detail is the exception: it goes to two columns at `--breakpoint-compact` and three at `--breakpoint-wide`. The engine coverage grid gains a third column at `--breakpoint-xwide`.
- **Grids of cards.** Grid column minimums and one-off layout sizes are local to the component and are not tokens.

## Component Conventions

The app has no shared component library. The global classes below live in `src/frontend/src/app/styles.css`; several other patterns exist as copies in feature components, and [Known Gaps](#known-gaps) lists them.

### Navigation

- **Primary links.** A signed-in user sees at most four primary links, in this order: Collection, Decks, Catalog, and Analytics. Analytics shows only while the session status reports the analytics capability. They sit in one `nav` named Primary Navigation.
- **The way home.** The brand links to `/`. There is no separate Home link.
- **Account menu.** One Account button opens a list of everything else, in this order: Glossary, Engine Coverage, API Docs (which leaves the app for `/api/docs`), Admin (administrators only), Settings, the theme control, and Sign Out last. The button and its list sit in one `nav` named Account. It is a disclosure: the button carries `aria-expanded` and `aria-controls`, and the list is plain links and buttons. It is not an ARIA menu, because the list holds links, a radio group, and a button, which a `menu` may not contain, and the links keep their native behaviour. While the list is closed, none of its items is focusable or exposed. Escape (wherever focus is), a press outside, a press on the item for the current address, a route change after the page's first navigation, the browser hiding the page, a failed sign-out, and focus leaving by Tab close it.
- **Placing a new entry.** A feature declares its entry in its manifest (`nav` in the feature's `index.ts`, typed by `src/frontend/src/shared/featureManifest.ts`) with a `placement` of `primary` or `menu` and an `order`. Each placement shows its entries by `order`, then by route name. Orders are spaced by ten, to leave room between. The shell's own menu links (`shellMenuLinks` in `src/frontend/src/app/features.ts`, today API Docs) merge into the menu by the same order. A new destination goes in the menu unless it is one of the few places an owner goes every visit.
- **Current page and section.** A link is marked `aria-current="page"` on its own route. A child route names the entry it belongs under in `meta.navSection`, by that entry's route name, and the entry is then marked `aria-current="true"`: Decks on a deck workspace, Settings on a settings sub-page. Both marks look the same.
- **Bottom bar.** At and below `--breakpoint-narrow` the primary links are a bar fixed to the bottom of the window, at least `--bottom-bar-height` tall plus the bottom safe-area inset, which the bar's background fills. It is the same `nav`, so there is one Primary Navigation landmark at every width, and it has no icons. The bar grows with the reader's font size and when a label breaks onto a second line, so the shell measures it (`src/frontend/src/app/bottomBar.ts`) and publishes `--bottom-bar-block-size`; the page's bottom padding, the bottom scroll padding, and the notice stack's position read that, with `--bottom-bar-height` standing in until the first measurement.
- **Signed out.** A signed-out visitor sees the brand, the theme control, and a Sign In link: no primary link, no Account button, and neither landmark.

### Buttons

- `.button` is the filled action: accent background, `--on-accent` text, strong weight.
- `.button.button-secondary` is the outlined action: transparent with link-coloured text, filling with `--accent-strong` on hover.
- A button that is working sets `aria-disabled="true"` rather than `disabled`, so it keeps keyboard focus, and its handler ignores further presses.
- `.text-link` is a strong inline link for a way out, such as returning to a list.
- `.face-button` is a toggle that marks its pressed state with `aria-pressed`.

### Links As Buttons

- An action that changes something is a `button` element.
- Navigation that should read as an action (Sign In, Edit) is a link with the `.button` classes. It stays a link, so it opens in a new tab and shows its address.

### Entry Controls

- Text, search, email, number, URL, and password inputs, multi-line inputs, and selects take one look from one global rule. A component adds only width, resize, and layout declarations.
- The control inherits its container's font size; the browser check holds it to at least 16 pixels.
- `aria-invalid="true"` gives the control a `--danger` border, which stays while the pointer is over it. A read-only input has a dashed border and muted text.
- A field is a `.field` wrapper holding a `label`, the control, an optional `.field-hint`, and a `.field-error` linked with `aria-describedby`.
- A box for a pasted list keeps the shared look and uses `--font-mono`.

### Comboboxes

- One combobox exists: Quick Add's Card Name field (`src/frontend/src/features/collection/CollectionQuickAddView.vue`). It follows the ARIA combobox pattern with its listbox under the field, not floating. The input carries `role="combobox"`, `aria-autocomplete="list"`, `aria-controls`, `aria-expanded`, and `aria-activedescendant`.
- Options are never focused. The active option carries `aria-selected="true"` and the focus ring drawn inside its edge, and a pointer press on an option makes it active and keeps focus in the field.
- Up and Down Arrow choose, Enter adds the active option and Shift+Enter opens its full form, Right Arrow at the end of the text lists the card's other prints, and Escape leaves that list for the card options. A hint under the field lists the keys, and a `role="status"` line below it says when nothing matches or the search failed.
- Quick Add's Add One queues each press in order rather than going busy, so it does not set `aria-disabled`.

### Choice Controls

- Checkboxes and radio buttons are native inputs tinted from the palette: `--accent` by default, and `--text-strong` for the radios inside segmented controls.

### Segmented Controls

- A segmented control is a group of native radio buttons laid out in a row inside a bordered shell. The label of the checked radio is filled with the accent, using `:has(input:checked)`.
- Arrow keys move the choice, as in any radio group. The checked radio is the current value.
- Five copies exist: the theme control, the collection sort, the catalog list context, the card form's finish choice, and the deck canvas view choice.

### Badges

- A badge is a short, non-interactive label: an engine coverage state, a mechanic status, a job state, a set code, a finish, a release date.
- Each feature styles its own badges, chips, and tags. They share small type (`--type-xs` or `--type-sm`) and a small or pill radius, and little else.

### Set Symbols

- The set badge (`src/frontend/src/shared/cards/SetBadge.vue` on the web, `src/ios/Grimoire/Components/Symbols/SetSymbol.swift` on the phone) shows a set's symbol on a small square with the badge background and a border: `2rem`, or `2.75rem` at its large size on the web. A set without a symbol shows its code. The badge is decorative and hidden from assistive technology, so the set's name or code always sits beside it as text.
- The symbol's colour shows the print's rarity: `--rarity-uncommon`, `--rarity-rare`, or `--rarity-mythic`. A common, special, or bonus print, or one with no known rarity, stays plain: the image's own colours on the web, the badge's text colour on the phone. A set's code is never tinted, because text needs more contrast than a symbol.
- The tint is the only sign of rarity on a print row, and assistive technology does not hear it. The search filters name rarities in words.
- **Web.** CSS cannot recolour what an image file draws, so a tinted badge holds a small SVG filter that keeps the image's shape and floods it with the tint. The filter is part of the page, so the image needs no CORS, no second request, and no Content Security Policy change, and a browser that cannot apply the filter shows the plain symbol. Each badge's filter has its own `id`.
- **iPhone.** The set images are templates, and `SetSymbol.tint(rarity:)` picks their colour.
- The deck canvas's badge does not pass a rarity yet, so it stays plain.

### Owned Counts

- An owned count is a pill from `src/frontend/src/features/collection/OwnedCount.vue`. A held count reads "Owned: {n}" in link colour with an accent border and links to the collection search for the card; a count of zero reads "Not Owned" as muted text.
- It shows nothing while the count loads, when the read fails, and while the collection is unavailable, so it never says "Not Owned" for a count it does not know.
- A catalog result counts the Oracle card's copies. A catalog detail print row and the featured print count that print's copies, sit outside the row's link, and add a secondary Add One button. The Add One shows only with a known count. Quick Add's options show the same text as plain text, never a link.

### Search Matches

- A search match in the collection list is a `mark` with the class `search-match`, styled in `src/frontend/src/features/collection/HighlightedText.vue` rather than the global styles: the filled-button pair (`--accent` behind `--on-accent`), and the system `Mark` and `MarkText` colours under forced colours.

### Dialogs

- A dialog is a native `dialog` element opened with `showModal()`, so the browser traps focus, closes on Escape, and dims the page with `--backdrop`. Everything outside an open dialog is hidden from screen readers, so text that changes while it is open is announced by a `role="status"` line inside it, as in `CollectionConfirmDialog.vue`.
- It is labelled by its heading through `aria-labelledby`, and focus moves into it when it opens.
- When it closes, focus returns to the control that opened it, or that had focus when a save opened it, with the focus ring showing.
- A confirm dialog states the question as its heading, says what will happen, and offers the confirming action and a way back (Cancel, Keep Editing in the edit confirmation, or Go Back in the admin dialog).
- Nine dialogs exist: the catalog's image viewer and filters, the collection's add-print dialog, delete confirmation, and edit confirmation (asked when an edit would remove copies), the backup import's replace and another-account confirmations, the deck confirmation, and the admin confirmation. Each component carries its own shell styles; the delete and edit confirmations share one component, `CollectionConfirmDialog.vue`, and the two backup import confirmations share another, `BackupReplaceDialog.vue`.

### State Panels

- **Loading.** A status line (`role="status"`) under the page header says what is loading, and says when a refresh is checking again. A paged list that is refreshing stays on screen, dimmed.
- **Empty.** In a list view, an empty state is a panel with an `h2` naming the state (No Cards Yet) and a sentence saying what to do next.
- **Problem.** A problem panel is a `section` labelled by an `h2` that names the problem, with a body sentence and a next step: a retry button, a sign-in link, or a link out. It stands in for the content that could not load. When the retry button leaves with the panel, focus moves to the restored content.
- **Notices.** `.notice`, `.notice-error`, and `.warning` are the global inline messages: they sit in the view, beside what they are about. A notice that is a live region stays in the accessibility tree while empty, so its text is announced when it arrives. A message about an action that the view does not already show goes in the shell's notice stack instead ([Action Notices](#action-notices)).

### Action Notices

An action notice is a short message the shell shows in a stack fixed to the bottom of the window, outside the routed view, so it outlives a redirect. The stack is `src/frontend/src/app/NoticeStack.vue`; a view raises a notice with `notify()` from `src/frontend/src/shared/notices.ts`.

- **When to use `notify()`.** Use it for the outcome of an action when nothing on the page the reader ends up on says it: a save or delete that leaves the view, a failure with no place of its own, a redirect the reader did not ask for. `notify()` also speaks the text once through the live region, so a view never calls both.
- **When to use `announce()`.** Use it when the page already shows the message and only assistive technology needs telling: a status line, a panel notice that takes focus, a preview that opens, progress such as Signing out. Those messages get no notice, because the reader would see them twice.
- **Three tones.** `success` has a stripe in the success color, `warning` one in the warning color, and `failure` one in the danger color. A warning always stays until dismissed or replaced. There is still no neutral tone: a message that is none of these belongs in the view.
- **What stays.** A success leaves by itself after five seconds, or ten when it carries a link. A warning, a failure, a success with Undo, and a success raised with `stays` remain until dismissed or replaced. At most three timed notices show; a fourth pushes out the oldest. Timers wait while the pointer is over the stack, while focus is inside it, while the window is hidden, and while a dialog is open.
- **Replacing.** A notice raised with a `key` replaces the one showing under that key. A notice with no key replaces one with the same tone and text, so a repeated failure shows once.
- **One action.** A notice carries at most one action: a link to the thing it names (View Card, View In Collection) or Undo. Undo is offered only where one call reverses the change exactly, which is a deck removal, a deck copies change, and an Add One. Undo keeps its label while it works; its answer replaces the notice.
- **Dismiss.** Every notice has a Dismiss button, and Escape dismisses the notice that holds focus. When the notice holding keyboard focus leaves, focus moves to the next notice, then the previous one, then back to where it came from, then to the view's heading. After a pointer press it goes straight back where it came from, without scrolling the page.
- **No filled control.** Undo and Dismiss are secondary buttons and a link is a text link, so a notice never adds a filled action to a view.
- **Reaching it.** The stack is a region named Notices, after the page content in the tab order, so a screen reader finds it among the landmarks and Tab reaches it after the last control of the page. The spoken text of a notice with an action ends by naming it: "Undo is available in Notices." The stack itself is not a live region. While notices show, the page's bottom scroll padding grows by the stack's height, so a control focused by keyboard scrolls clear of it.
- **Placement.** Below 48rem the stack runs across the bottom of the window; from 48rem it sits in the bottom-right corner, at most 24rem wide. At and below `--breakpoint-narrow`, for a signed-in user, it sits above the bottom bar, so neither covers the other. It uses `--layer-notice`, above menus and the header and below the skip link.

### Tables

- Tabular data is a native `table`. Every header cell carries a `scope`, and all tables but one carry a `caption`.
- A wide import preview table sits in a wrapper that scrolls sideways, so the page itself never does.
- Each table's cell styles are local to its component.

### Disclosures

- One disclosure exists (art and memorabilia prints on catalog detail), a native `details` with a `summary` that says what is inside.

## Interaction Rules

- **Focus ring.** Every focusable element shows the global ring on `:focus-visible`: `--focus-width` of solid `--focus`, offset by `--focus-offset`. A focusable region, such as a results list, uses `--focus-offset-region`. The ring is visible on every interactive element, which the `vue-frontend-application` spec's Accessible Responsive Baseline requires. Where a control shows it somewhere else, the same ring is drawn there, as the theme control does on its label.
- **Focus management.** When the path changes, focus moves to the new view's `h1`, or to `main` when there is none. A return to the collection list from an entry's card page or edit form then moves it on to that entry's link, scrolled into view. A query-only change leaves focus alone. When content holding the focused control is replaced, `useFocusRecovery` in `src/frontend/src/shared/focusRecovery.ts` moves focus to a named target instead of letting it fall to the page body. Dialogs return focus to their opener.
- **Skip link.** The first element on every page is a Skip To Main Content link, hidden until focused, that jumps to `main`.
- **URL as state.** Search text, filters, sort order, and page number live in the route's query, so a view can be reloaded, shared, and stepped through with Back. Views read their state from the route and write changes with the router.
- **Page titles.** The document title is the route's title followed by the app name. The catalog, collection, glossary, and engine coverage detail views put the loaded item's name first.
- **Preview before commit.** An import shows a preview of what it would change and saves only when the reader confirms: a ManaBox CSV import's preview shows what it would add, and a backup import's preview also shows what it would update and delete. The server rebuilds the preview at save time and refuses a stale one. A delete asks in a confirm dialog first, and so do an edit that removes copies, a backup replace that deletes copies, and adding the copies of another account's backup.
- **Reduced motion.** A transition either sits inside `prefers-reduced-motion: no-preference` or is switched off under `prefers-reduced-motion: reduce`.
- **Announcements.** There are two paths to the shell's polite live region. `announce()` in `src/frontend/src/shared/announcer.ts` speaks a message the page already shows, or that only assistive technology needs; views may also announce in their own `role="status"` region. `notify()` in `src/frontend/src/shared/notices.ts` shows a visible action notice and speaks it once through the same region. A message that must outlive the view, such as the outcome of a save that redirects, goes through `notify()` ([Action Notices](#action-notices)).
- **Entry text size.** Entry controls never set a font size below 16 pixels, because a smaller one makes iOS zoom the page on focus. The `frontend-design-system` spec governs this.
- **Busy controls.** A button that is working stays in place and stays focusable, so the reader's focus is not dropped to the page body.

## Voice And Copy

The owner chose the first four on 2026-12-05, as three decisions (casing, audience, and one filled action per view) ([decision record 0008](../decisions/0008-interface-copy-conventions.md)). The last three are working conventions that follow from them. The app follows some of these only in part; [Known Gaps](#known-gaps) says where.

- **Title Case for every label.** Headings, buttons, links, navigation, field labels, table headers, and stat labels are in Title Case, with every word capitalised: Save Card, Return To Catalog, Skip To Main Content.
- **Sentence case for sentences.** Ledes, hints, status lines, messages, and body copy are sentences.
- **Written for any signed-in user.** Copy says what happened and what the reader can do. Operator detail (commands, trace identifiers, internal names) sits behind a Details disclosure, not in the main message.
- **One filled action per view.** A view has at most one filled button: the action the reader most likely wants. Every other action is secondary or a link.
- **One verb per action.** The same action has the same label everywhere: one word for trying again, one for saving, one for dismissing.
- **No ellipses on buttons.** A button keeps its label while it works. Progress is said in the status line, where an ellipsis is fine.
- **Name the thing.** A button says what it acts on when more than one thing is on screen (Save Card, Confirm Delete). An action repeated on every row of a list (Edit, Delete) already carries an accessible name that includes the row's name.

## Adding Or Changing A Token

1. Look for an existing token first. By convention, a value within two pixels of a token uses the token.
2. Add or change the token in the `/* foundations */` block of `src/frontend/src/app/styles.css`. Token names so far use lowercase letters and hyphens.
3. Add or change its row in [Foundations](#foundations) in the same change, with the value written exactly as the block has it.
4. Run `pnpm run frontend:check`.

Three frontend tests hold this together. None pins a list of allowed token names; a new text or indicator colour also needs a contrast pair in `palette.test.ts`.

- `src/frontend/src/app/foundations.test.ts` fails on a literal in a governed property, a width condition outside the breakpoint tokens, or a font family token that names a font nothing provides.
- `src/frontend/src/app/designSystemGuide.test.ts` fails when a token is missing from this guide, when the guide lists a token the block does not define, when the two values differ, when a token row is malformed or out of the block's order, or when the Allowed Literals or System Fonts table differs from the check's list.
- `src/frontend/src/app/palette.test.ts` fails on a literal colour outside the palette blocks, a token no block defines, or a palette pair below its contrast limit.

A palette token follows the same pattern in the palette blocks: add it to all three, and keep the two dark blocks identical.

## Known Gaps

Each item is something the app does not do today.

**Components**

- There is no shared problem panel. Ten components carry their own copy of the panel styles, and the copies behave in two ways.
- There is no shared dialog shell or confirm dialog. The nine dialogs use two different backgrounds, four of them are separate confirm components, and unlinking a sign-in method in settings asks through the browser's own prompt.
- There is no shared segmented control. The five copies differ in markup and size.
- There is no shared badge. About fourteen badge, chip, and tag styles exist.
- The deck canvas's set badge does not show rarity.
- There is no shared card image, page header, pagination, data table, fact list, stat tile, panel surface, empty state, or status line. Each exists as copies.
- There is no danger button. A destructive confirmation uses the filled accent button.
- Busy and unavailable buttons look alike: both are dimmed with a progress cursor, and the dimmed label falls below the 4.5:1 the palette test holds text to in the light palette (about 3.7:1). Buttons have no active state.
- There are no loading placeholders. A loading view shows its status line and no content.

**Foundations**

- `body` sets no line height. Text without a line-height token of its own uses the browser's default.
- Seven controls are 40 pixels tall instead of `--control-height`: the options of the five segmented controls, the deck import source options, and the deck card menu items.
- Page titles come in two sizes. Catalog, glossary, engine coverage, admin, and analytics titles use `--type-title`; other views take the larger `--type-hero`.
- Prose widths are not all `--measure`: the page lede is 58 characters, and several panels cap at 50, 62, or 70.
- Workspace pages use the same 70rem page column (`--content-width`) as every other view.
- The rule list in the glossary sets its indent from script (`src/frontend/src/features/glossary/RuleTextList.vue`), outside the foundations check.
- A refreshing list fades to an opacity that no token names.
- There is no print style.

**Feedback And Safety**

- Undo exists for three changes only: removing a card from a deck, changing a card's copies, and an Add One from the catalog or Quick Add. Deleting a collection entry, deleting a deck, setting or removing a commander, adding a card from search, a collection add from the card form or the add-print dialog, and saving an import cannot be undone.
- Undo covers the last deck change only. A second removal or copies change replaces the first one's Undo, and any other change to the deck withdraws it. In the catalog, a second Add One replaces the first one's Undo the same way; Quick Add's log keeps an Undo on every row of the visit.
- A sign-in through an external provider shows no confirmation: the page reloads from the provider with nothing to say it worked. A sign-in from an emailed link does.
- A session recheck or a retry that fails again changes nothing visible.
- There is no unsaved-work guard on leaving a page. Edits are dropped without a question when the reader follows a link.
- Leaving a live playtest asks for no confirmation.

**Navigation**

- The document title names the loaded item on four detail views only. Other views that load one item, such as the deck workspace, show the route's title.
- Home's Your Decks list follows the deck list's order, which a card edit does not change, so the deck worked on last is not always first.
- Home's deck rows show no card count.
- The bottom bar has no icons.
- Home sends no product event: not `value_surface_engaged` for showing the collection value, and none for the add context of Add Cards.
- Home reads the whole collection list (compressed when the browser asks) for three totals on every visit. No endpoint answers the totals alone.

**Copy**

- Not every label is in Title Case. Stat labels, some table headers, some buttons, and some field labels are in sentence case.
- Operator wording is inline. Problem panels name commands, database states, and trace identifiers in their main message, with no Details disclosure. One action notice carries it too: the external approval says "The external identity was linked and you are now signed in."
- The engine coverage problem text still names the rules support manifest, which is the artifact's name.
- The engine coverage region's tier label and the format page's status links read "Not supported", while the badge reads "Engine: Not Supported".
- Several views hold more than one filled action.
- Retry, save, and dismiss each go by more than one label (Retry, Try Again, Check Again).
- Buttons show an ellipsis while they work (Saving…, Checking…).
- The sign-in heading is spelled two ways (Sign In Required, Sign-In Required).
- Dates and numbers are formatted by several helpers, not by one formatter that follows the account locale. Most counts on the collection, Home, catalog list, and analytics pages share `formatCount` in `src/frontend/src/shared/numbers.ts`, which always writes them the US English way (11,718).

**Scope Of The Checks**

- The foundations check reads style sheets and component style blocks only. A style set from script is not checked.
- Layout sizes are not tokens and are not checked.
