## Context

See `proposal.md` for the motivation. The facts that shape the approach, read at `main` commit `d1a01b2b`:

- `src/frontend/src/app/styles.css` (668 lines) holds the palette in three marked blocks (light, dark for a dark system, dark by choice) and the global rules. `:root` also defines three layout tokens: `--content-width`, `--radius`, and `--header-height`. `AppShell.vue` sets a fourth, `--header-block-size`, at run time.
- `src/frontend/src/app/palette.test.ts` enforces the palette. Three of its details block new tokens today:
  - its allowed non-colour tokens are a hard-coded set of four names (`layoutTokens`);
  - its token regexes, `--([a-z-]+)` and `var\(--([a-z-]+)`, stop at a digit;
  - it pins the literal text `outline: 0.2rem solid var(--focus); outline-offset: 0.2rem;` in `ThemeControl.vue`.
- 63 of 74 `.vue` files carry a scoped `<style>` block: about 4,900 lines and 2,837 declarations. There is no component library and no CSS preprocessor, and the stack rules allow a styling dependency only when a feature shows the need. This change adds none.
- The values cluster. The audit's tallies (uses in brackets): radius `var(--radius)` (38), 0.45rem (31), 0.55rem (12); font size 0.75rem (13), 0.9rem (13), 0.78rem (10), 0.85rem (10); gap 0.75rem (34), 1rem (32), 0.5rem (26); weight 700 (52), 650 (35); line height 1.55 (34), 1.5 (14); `min-height: 2.75rem` (30).
- `Inter` heads the font stack and nothing loads it. It is not installed on the owner's machine, so the owner sees the system font today.
- The docs checker requires every guide under `docs/` to be listed in `docs/README.md`, and a decision record to follow the format in `docs/decisions/decision-index.md`. A current document may not introduce a requirement, so the rules this change enforces live in the new capability's spec, and the guide's other conventions are guidance.

## Owner Decisions (2026-12-05)

The owner answered seven questions on 2026-12-05, taking the recommended option for each:

1. **Shape:** a foundation change first (this one), then focused changes.
2. **Follow-ups:** queue all six in the order under Later Changes; each gets its own plan and approval.
3. **Guide home:** `docs/design/design-system.md`, linked from `AGENTS.md`.
4. **Enforcement:** a test covers every scale, spacing included. Grid column minimums and one-off layout sizes stay free.
5. **Typeface:** the system font, stated on purpose. Georgia stays for display headings.
6. **Casing:** Title Case for every label (headings, buttons, links, navigation, field labels, table headers, stat labels), every word capitalised as today; sentences, hints, and messages stay sentence case.
7. **Audience:** copy is written for any signed-in user; operator detail (commands, trace ids, internal names) sits behind a Details disclosure.

At plan approval on 2026-12-05 the owner also accepted: deferring base line height and 44 pixel controls to Shared Components; the three Listed Larger Moves; one filled action per view as a convention; and invalid controls keeping their border on hover.

Decisions 6 and 7 are recorded in the guide as conventions and listed under its Known Gaps; later changes make the app follow them (Later Changes).

## Goals / Non-Goals

**Goals:**

- One place defines each foundation value, and a test keeps literals out, the way the palette works.
- The guide is true on the day it lands: it documents what the app does, states the conventions the owner chose, and names every place the app falls short.
- What the owner sees does not change beyond the snaps and fixes this design lists.

**Non-Goals:**

- New shared components, or merging the copied patterns. The audit record below assigns them to later changes.
- New colour tokens (`--surface-overlay`, hover, selected, disabled). They arrive with the components that need them.
- A base line height on `body`. It would make every badge, table row, and navigation link taller, so it lands with the change that gives those patterns one class each.
- Raising the seven 40 pixel controls to 44 pixels, which changes the segmented controls the Shared Components change rebuilds.
- Governing layout sizes: `width`, `height`, their `min-` and `max-` forms, `inset`, grid templates, `flex-basis`, and transforms stay free.

## Global Constraints

Every value here is exact. A token name uses lowercase letters and hyphens.

### The Foundations Block

One block in `styles.css`, placed directly after the palette blocks and marked exactly:

```css
/* foundations */
:root {
  …
}
```

It holds every token in the tables below and nothing else. The existing `:root` rule keeps `color`, `background`, `font-family: var(--font-sans)`, `font-synthesis`, and `text-rendering`; its three layout tokens move into the block (`--radius` is renamed `--radius-lg`).

### Tokens

| Token | Value | Role |
| --- | --- | --- |
| `--font-sans` | `ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif` | Body and controls |
| `--font-serif` | `Georgia, "Times New Roman", serif` | Display headings |
| `--font-mono` | `ui-monospace, SFMono-Regular, Menlo, Consolas, monospace` | Pasted lists |
| `--type-micro` | `0.6rem` | Glyph-sized text inside set badges and mana symbols |
| `--type-xs` | `0.75rem` | Uppercase labels, tags |
| `--type-sm` | `0.875rem` | Meta text, badges, hints, table heads |
| `--type-base` | `1rem` | Body |
| `--type-md` | `1.1rem` | Card headings, `h3`, brand |
| `--type-lg` | `1.25rem` | Row titles, small stat values |
| `--type-xl` | `1.4rem` | Panel headings |
| `--type-stat` | `1.9rem` | Stat values |
| `--type-lede` | `clamp(1rem, 2vw, 1.15rem)` | Page lede |
| `--type-heading` | `clamp(1.35rem, 3vw, 1.75rem)` | `h2` |
| `--type-title` | `clamp(2.1rem, 6vw, 3.5rem)` | Page title |
| `--type-hero` | `clamp(2.35rem, 7vw, 4.75rem)` | Home and account panel title |
| `--weight-regular` | `400` | Resets |
| `--weight-display` | `500` | Serif headings |
| `--weight-semibold` | `600` | A few semibold labels (kept so no face changes on Windows) |
| `--weight-label` | `650` | Labels, definition values |
| `--weight-strong` | `700` | Strong text, buttons, sans headings |
| `--leading-display` | `0.98` | Page titles |
| `--leading-snug` | `1.5` | Compact copy |
| `--leading-body` | `1.55` | Paragraphs |
| `--leading-relaxed` | `1.6` | Ledes, rules text |
| `--tracking-tight` | `-0.035em` | Page titles |
| `--tracking-brand` | `0.02em` | Brand name |
| `--tracking-caps` | `0.08em` | Uppercase labels |
| `--tracking-eyebrow` | `0.12em` | Eyebrows |
| `--space-hair` | `0.125rem` | Badge block padding |
| `--space-xxs` | `0.25rem` | Hairline gaps |
| `--space-xs` | `0.375rem` | Label-to-control and icon gaps |
| `--space-sm` | `0.5rem` | Tight groups, chip gaps |
| `--space-md` | `0.75rem` | Default gap inside a component |
| `--space-lg` | `1rem` | Gap between cards; card padding |
| `--space-xl` | `1.25rem` | Callout inline padding |
| `--space-xxl` | `1.5rem` | Block-to-block margin |
| `--space-section` | `2rem` | Section break |
| `--space-section-lg` | `2.5rem` | Large section break |
| `--pad-panel` | `clamp(1rem, 3vw, 1.5rem)` | Panel padding |
| `--pad-overlay` | `clamp(1.25rem, 4vw, 2rem)` | Dialog and problem-panel padding |
| `--pad-hero` | `clamp(1.5rem, 5vw, 3rem)` | Home and account panel padding |
| `--pad-page` | `clamp(2.5rem, 8vw, 6rem)` | Block padding of `main` |
| `--radius-xs` | `0.35rem` | Tags, menu items |
| `--radius-sm` | `0.45rem` | Controls, notices, thumbnails |
| `--radius-md` | `0.55rem` | Nested cards, segmented shells |
| `--radius-lg` | `0.75rem` | Panels, dialogs |
| `--radius-card` | `0.9rem` | Full-size card art |
| `--radius-pill` | `999px` | Pills |
| `--elevation-overlay` | `0 1.25rem 3.5rem var(--shadow)` | Dialogs, the hero panel |
| `--elevation-popover` | `0 0.75rem 2rem var(--shadow)` | Menus |
| `--duration-fast` | `150ms` | Every transition |
| `--ease-standard` | `ease-out` | Every transition |
| `--layer-header` | `10` | Sticky header |
| `--layer-popover` | `20` | Menus |
| `--layer-skip` | `100` | Skip link |
| `--focus-width` | `0.2rem` | Focus ring width |
| `--focus-offset` | `0.2rem` | Focus ring offset on controls |
| `--focus-offset-region` | `0.5rem` | Focus ring offset on focusable regions |
| `--stripe-width` | `0.3rem` | Status stripe on notices and panels |
| `--content-width` | `70rem` | Page column (unchanged) |
| `--header-height` | `5rem` | Minimum header height (unchanged) |
| `--width-form` | `46rem` | Forms and narrow panels |
| `--measure` | `60ch` | Prose width |
| `--control-height` | `2.75rem` | Minimum height of an interactive control |
| `--breakpoint-narrow` | `34rem` | The header stops being sticky at and below it |
| `--breakpoint-compact` | `40rem` | Catalog detail's two-column layout starts |
| `--breakpoint-medium` | `48rem` | Most two-column layouts start |
| `--breakpoint-wide` | `60rem` | Catalog detail's three-column layout starts |
| `--breakpoint-xwide` | `75rem` | Rules support's three-column grid starts |

Type size tokens use the `--type-` prefix so they cannot be mistaken for the palette's `--text` colours.

A breakpoint token cannot be read inside `@media`; the tokens exist so the test and the guide have one source for the values.

### Governed Properties

The literal check covers these properties in `styles.css` outside the palette and foundations blocks and in every component style block:

- `font`, `font-family`, `font-size`, `font-weight`, `line-height`, `letter-spacing`
- `gap`, `row-gap`, `column-gap`
- `padding`, `margin`, and every side and logical form of both
- `border-radius` and its corner forms
- `box-shadow`
- `z-index`
- `transition`, `transition-duration`, `transition-timing-function`, `animation`, `animation-duration`
- `outline`, `outline-width`, `outline-offset`
- `border`, `border-width`, and every side and logical form of both (width part only)

The check scopes to style sheets and `<style>` blocks. A style set from script is outside it (one exists: `RuleTextList.vue` in the glossary feature sets an indent from depth); the guide lists it as a Known Gap.

In a governed property, a value may contain only:

- `var(--token)` references, where each token is a foundation token, a palette token, or a reference with a fallback. A fallback must itself be a `var()` reference (which follows these same rules): a literal fallback fails, `0` and the hairlines included. A custom property declared in any style source outside the palette and foundations blocks fails the check, whatever reads it (none exists today); a fallback reference passes only for a property no style source declares;
- the global keywords `inherit`, `initial`, `unset`, and `revert`, in any governed property;
- per property: `auto` in margins; `none` in `box-shadow`, `transition`, `animation`, `outline`, and `border`; `normal` in `line-height`, `letter-spacing`, and gaps; border and outline styles (`solid`, `dashed`, `dotted`) and `currentColor` in `border` and `outline`; CSS property names in `transition`;
- `0` in any governed property;
- the hairline lengths `1px`, `-1px`, and `2px` in `border`, `outline`, gap, and margin properties only;
- percentages in padding, margin, gap, and `border-radius`;
- `calc()`, `min()`, `max()`, and `clamp()` whose operands follow these same rules, plus unitless numbers used as multipliers or divisors inside any of them. Inside a math function, a multiplied or divided term may hold only tokens, percentages, `0`, and unitless numbers, at any depth (in a group, a nested math function, or a fallback) and never a literal length: `calc(12 * (1px))` is a literal written as a product, so the hairlines fail there too. A multiplied token is accepted; the guide says to prefer a named token. (`styles.css` has `max(1rem, (100% - var(--content-width)) / 2)`, which becomes `max(var(--space-lg), (100% - var(--content-width)) / 2)` and passes).

Everything else fails, including: any other number with or without a unit; a font family name or quoted string (`font-family` takes `var(--font-…)` or `inherit` only); a size or weight keyword (`small`, `bold`, `thick`); and a timing keyword (`transition` timing takes `var(--ease-…)` only). `font: inherit` is the only `font` shorthand allowed. Padding and margin here include `scroll-padding` and `scroll-margin`. These lists live as exported constants in `styleSources.ts` (`allowedLiterals`, `systemFonts`); the guide repeats them in two tables the guide test compares.

### Width Breakpoints

Every `@media` width condition is written in range syntax against a `rem` value equal to one of the five breakpoint tokens: `(width >= 48rem)`, `(width < 48rem)`, or `(width <= 34rem)`. `min-width`, `max-width`, pixel values, and the `59.99rem` style of offset are not used. `prefers-color-scheme` and `prefers-reduced-motion` conditions are not width conditions.

### Snap Rules

Each existing literal in a governed property becomes the token the table below names; the table governs. For a literal the table does not list, the implementer stops and reports it: no snap is improvised. The limit is two pixels per edge at a 16 pixel root (0.125rem), 0.02em for tracking, and 0.05 for line height; a clamp is judged across the whole width range. Moves beyond the limit are allowed only where Listed Larger Moves names them. The known snaps:

| Scale | Literal → Token |
| --- | --- |
| Type size | 0.55, 0.65 → `micro`; 0.7, 0.72, 0.75, 0.78, 0.8 → `xs`; 0.82, 0.85, 0.9, 0.92 → `sm`; 1 → `base`; 1.05, 1.1, 1.15 → `md`; 1.2, 1.25 → `lg`; 1.35, 1.4, 1.5 → `xl`; 1.9 → `stat`; the four clamps → their tokens |
| Weight | 400 → `regular`; 500 → `display`; 600 → `semibold`; 650 → `label`; 700, 750 → `strong` |
| Line height | 0.98 → `display`; 1.5 → `snug`; 1.55 → `body`; 1.6, 1.65 → `relaxed` |
| Tracking | −0.035em → `tight`; 0.02em → `brand`; 0.06em, 0.08em → `caps`; 0.12em, 0.13em → `eyebrow` |
| Spacing | 0.05–0.15 → `hair`; 0.2, 0.25, 0.3 → `xxs`; 0.35, 0.4 → `xs`; 0.45, 0.5, 0.55, 0.6 → `sm`; 0.65, 0.7, 0.75, 0.8, 0.85 → `md`; 0.9, 1 → `lg`; 1.15, 1.25 → `xl`; 1.5 → `xxl`; 2 → `section`; 2.5 → `section-lg`; `clamp(1rem, 3vw, 1.5rem)` → `pad-panel`; `clamp(1.25rem, 4vw, 2rem)` → `pad-overlay`; `clamp(1.5rem, 5vw, 3rem)` → `pad-hero`; `clamp(2.5rem, 8vw, 6rem)` → `pad-page`; the three one-off panel clamps as Listed Larger Moves says |
| Radius | 0.35 → `xs`; 0.4, 0.45, 0.5 → `sm`; 0.55, 0.6, 0.65 → `md`; 0.75 and `var(--radius)` → `lg`; 0.9 → `card`; 999px → `pill`; `50%` stays a percentage |
| Shadow | the two existing shadows → `overlay` and `popover` |
| Motion | 120ms, 150ms → `duration-fast`; `ease-out` → `ease-standard` |
| Layer | header 5 → `layer-header`; card menu 5 → `layer-popover`; skip link 10 → `layer-skip` |
| Focus | width 0.2 → `focus-width`; offset 0.2, 0.25 → `focus-offset`; offset 0.5 → `focus-offset-region` |
| Stripe | 0.2, 0.25, 0.3, 0.35rem border stripes → `stripe-width` |
| Sizes (exact matches only) | `min-height: 2.75rem` → `control-height`; `max-width: 46rem` → `width-form`; `max-width: 60ch` → `measure` |
| Breakpoints | `768px`, `48rem` → medium; `max-width: 767px` → `(width < 48rem)`; `max-width: 34rem` → `(width <= 34rem)`; `40rem` to `59.99rem` → `(width >= 40rem) and (width < 60rem)`; `34rem`, `60rem`, `75rem` keep their values |

#### Listed Larger Moves

Three one-off panel paddings take a shared token and move more than two pixels. All three are padding inside a dialog or panel:

| File | Today | Token | Move |
| --- | --- | --- | --- |
| `CatalogFiltersDialog.vue` | `clamp(1rem, 4vw, 1.75rem)` | `--pad-overlay` | 4 pixels more at 390 and at 1440 |
| `CatalogImageDialog.vue` | `clamp(1rem, 4vw, 1.5rem)` | `--pad-panel` | none at 390 or 1440; up to 6 pixels less between about 400 and 800 |
| `RulesSupportOverview.vue` | `clamp(1rem, 3vw, 1.25rem)` | `--pad-panel` | 4 pixels more at 1440 |

A snap of two opposite edges adds up: notices and warnings whose block padding goes from 0.85rem to 0.75rem become 3.2 pixels shorter.

### Defect Fixes

- **Entry controls.** The global rule at `styles.css` `input[type="search"], input[type="email"], select` widens to `input:not([type]), input[type="text"], input[type="search"], input[type="email"], input[type="number"], input[type="url"], input[type="password"], textarea, select`, and `[aria-invalid="true"]` marks `input`, `textarea`, and `select`. The hover rule is written `…:hover:not([aria-invalid="true"])`, so hovering never hides the invalid border (today the hover selector outranks the invalid one). The local copies, with their local hover and invalid rules, go from `CollectionCardForm.vue`, `DeckFormView.vue`, `AdminConsoleView.vue`, `DeckSearchPanel.vue`, `PlaytestActions.vue`, and `DeckImportPanel.vue`; a deck list box keeps only `font-family: var(--font-mono)`. Width, resize, and layout declarations stay local.
- **Choice controls.** One global rule: `input[type="checkbox"], input[type="radio"] { accent-color: var(--accent); }`. Component rules that set `accent-color` to a palette token stay.
- **Typeface.** `Inter` leaves the stack (`--font-sans` above).

### Contrast Pairs Added

`palette.test.ts` adds, at 4.5:1 in both palettes: `accent` on `bg`, `surface`, `surface-raised`, and `surface-sunken`; and `danger-text`, `success-text`, and `warning-text` on `surface-raised` and `surface-sunken`. The plan review computed every added pair with the test's method; all pass (lowest: light `accent` on `surface-raised`, 5.21).

## Decisions

### 1. A New Capability, Not More Requirements In `vue-frontend-application`

`frontend-design-system` owns the tokens, their enforcement, the guide, and the control baseline. The six later changes add their rules to it (component anatomy, feedback, navigation, copy), so the experience requirements in `vue-frontend-application` stay about behaviour. Alternative: add the requirements to `vue-frontend-application`, already 558 lines and 17 requirements; rejected because design rules would be scattered among feature behaviour.

### 2. Enforce By Reading The Styles, Not A List

The check reads the palette blocks and the foundations block and treats what they define as the allowed tokens. A token used with a fallback (`var(--header-block-size, …)`) is allowed without a list. This removes `layoutTokens`. Alternative: extend the pinned set; rejected because every new token would need a second edit, and a pinned list is the trap the palette test already fell into.

### 3. A Property-Based Literal Check

The check parses each style source into declarations with a small tokenizer (comments stripped, `@media` preludes kept, nested braces followed) and tests the value of each governed property against the Global Constraints. It is text-based like the palette test; no CSS parser dependency is added. Alternative: a Stylelint setup with a custom plugin; rejected as a new styling dependency the stack rules do not yet justify.

### 4. Digit-Free Token Names, And Regexes That Allow Digits Anyway

Token names use words (`xxs`, `section-lg`), which matches the palette's style. The token regexes still widen to `[a-z0-9-]`, so a later token with a digit is read whole. No token in this change needs it.

### 5. Snap To The Nearest Token; Stop On A Large Move

The owner sees the same interface afterwards. The two pixel limit is checked twice: by the rule (the implementer reports instead of snapping), and by a before-and-after screenshot comparison of the 23 audited screens, read by eye with a pixel difference as an aid (Evidence). The baseline was captured on 2026-12-05 from `main` at `d1a01b2b` in the disposable test stack with the browser tests' fixtures; the comparison is captured the same way from the build branch before it merges.

### 6. One Build Branch, Converted In Batches, One Merge To `main`

The governance spec requires the full gate before each topic branch merges to `main`. Six merges would mean six gates, so the change has one trunk merge: every group's part branch is cut from, and merges back into, `change/formalize-ui-design/a` (the build branch), and only the build branch merges to `main`, after one `pnpm validate`. Part branches take slice letters (`b` to `e`).

The literal check lands in group 2, while most component files still hold literals. `foundations.test.ts` therefore carries a temporary `pending` list of feature directories it skips. Setting `FOUNDATIONS_SCOPE` to a comma-separated list of directories makes it check exactly those, pending or not, so each batch can show a green run for its own directories. Group 6 deletes the list and the variable before the build branch merges, so neither reaches `main`. A token a batch finds it needs is added by the orchestrator: the block on the build branch, the guide row on branch `e` (or on the build branch once `e` has merged), then merged into the batch. Alternative: one implementer converts all 63 files; rejected as too large to review.

### 7. The Guide Documents The Present And Names Its Gaps

The guide's Foundations section is checked against the styles. Its other sections state conventions: the ones the app follows (page skeleton, state panels, native controls, URL as state, focus management, preview before commit), and the ones the owner chose that the app does not follow yet (Title Case everywhere, one filled action per view, copy for any signed-in user). A Known Gaps section lists the second kind as present-tense absences, as the README does for product gaps. It names no later change: a current document may not commit to unproposed work, so the mapping from gap to change stays in this design's Later Changes and in record 0008's Becomes Current When. The guide introduces no requirement; the spec does.

### 8. The Authority Map Gains A Row

The README's authority map is itself a requirement of `current-state-documentation`, which lists each owner by path. This change modifies that requirement to add `docs/design/**`, and the README row lands with the guide.

### 9. Two Decision Records

A record carries one current state, so the choices split:

- `docs/decisions/0007-frontend-design-system.md`: hand-written CSS with enforced tokens over a component or styling library, and the system font over a shipped one. Status `Accepted`, current state `Current`. It links record 0003, which chose app-owned CSS tokens at bootstrap, and says it extends that record.
- `docs/decisions/0008-interface-copy-conventions.md`: Title Case for every label, copy written for any signed-in user, and one filled action per view (confirmed by the owner at plan approval on 2026-12-05). Status `Accepted`, current state `Not current`, with a Becomes Current When section naming the Copy Sweep change in plain text.

A record may link only main specs, archived changes, records, and the index, and this capability's main spec does not exist until archive. The records therefore land without a `Related` link to it; the archive step adds the link and writes the main spec's Purpose (the archive tool writes a placeholder for a new capability).

## Interfaces

### Group 2 Produces

- `src/frontend/src/app/styleSources.ts`:
  - `styles: string`: the text of `styles.css`.
  - `styleText(source: string): string`: every `<style>` block of one component source, joined.
  - `componentStyles: [path: string, css: string][]`: each `.vue` file's concatenated `<style>` text.
  - `markedBlock(marker: string): string`: the body of the block after `/* <marker> */`.
  - `declaredTokens(css: string): Record<string, string>`: custom property names (without `--`) to values.
  - `declarations(css: string): { property: string; value: string; media: string | null }[]`.
  - `mediaPreludes(css: string): string[]`.
  - `fontFaceFamilies(css: string): string[]`: the family each `@font-face` rule loads, without quotes.
  - `GovernedGroup`: the name of a group of governed properties (`font`, `gap`, `padding`, `border`, and the rest).
  - `governedGroup(property: string): GovernedGroup | null`: the group that governs a property, or `null` when the property is free. It ignores a `-webkit-` or `-moz-` prefix and counts `grid-gap`, `grid-row-gap`, and `grid-column-gap` as gaps.
  - `allowedLiterals: Record<'every governed property' | GovernedGroup, readonly string[]>`: the literals allowed everywhere under the first key, then the extra literals of each group. `<percentage>` and `<property-name>` stand for a class of values.
  - `systemFonts: readonly string[]`: the system font names.
- `src/frontend/src/app/foundations.test.ts`, with `pending` and `FOUNDATIONS_SCOPE` as Decision 6 describes. It owns the literal, breakpoint, and font family checks, and it also rejects an undefined token inside a governed value; `palette.test.ts` owns the general undefined-token check, in any property.
- The foundations block in `styles.css`.

### Groups 3 To 5 Consume

The foundations block and the scoped run: `FOUNDATIONS_SCOPE=<directories> pnpm --filter @grimoire/frontend exec vitest run src/app/foundations.test.ts`. They do not edit `foundations.test.ts`, `styleSources.ts`, `styles.css`, or `palette.test.ts`.

### Group 7 Produces

- `docs/design/design-system.md`, whose Foundations section holds one table row per token in the form `` | `--token` | `value` | role | ``.
- `src/frontend/src/app/designSystemGuide.test.ts`, which reads the guide with `node:fs` (the guide is outside the frontend root, which the import boundary rule forbids importing) and checks that the guide's token rows match `declaredTokens(markedBlock('foundations'))` both ways, and that its Allowed Literals and System Fonts tables match `allowedLiterals` and `systemFonts`.

## Review Focus

- **False passes in the literal check.** Could a literal hide in a shorthand (`font`, `border`, `transition`), a multi-value padding, a nested function, a token fallback, a local custom property, a `@media` block, or a second `<style>` block? Does an unlisted font family fail? The test's own cases must include a rejected example of each.
- **Visible drift.** Any snap over two pixels, any element that changes size because a copy of the input rule carried a declaration the global rule lacks, and focus rings after the offset snap.
- **Specificity.** Removing a scoped copy of the input rule leaves the global rule to win; scoped rules that still target the control must not be silently overridden or left overriding.
- **The pending list is gone** at the end, with no trace of `FOUNDATIONS_SCOPE`.
- **Guide accuracy.** Each convention the guide says the app follows is true in the code; each Known Gap names real places.

## Risks / Trade-offs

- [A text-based check misreads unusual CSS] → the tokenizer has its own unit tests with nested functions, comments, and multi-block files; a parse it cannot follow fails instead of passing.
- [Sub-pixel snaps shift a layout enough to break a browser test] → the full `pnpm validate` runs before merge, and the screenshot comparison flags any screen whose difference is not confined to edges.
- [Three parallel batches touch shared patterns differently] → the snap table is exact, and the branch review compares the batches.
- [Removing local invalid rules changes which rule wins] → the hover rule excludes invalid controls, and a browser test asserts an invalid control keeps its border on hover.
- [The broad `shared` claim on component files collides with another frontend change] → edits stay inside style blocks, the build is short, and `main` is merged into the build branch before it merges back. While this change is `building`, another change cannot claim an `owned` path under `features/`; none is planned.
- [The guide goes stale] → its token tables are tested; its Known Gaps shrink only through changes that edit the guide.

## Later Changes

**Superseded on 2026-12-05.** After the build the owner asked for a product review of how the app is used, and replaced this queue with six changes in this order: Visible Feedback; Navigation And Home; Collection Lookup And Quick Add; Deck Builder Loop; Goldfish And Export; Analytics That Answers Questions. The audit findings below stay open and are carried by whichever of those changes touches the same code; Shared Components and Copy Sweep are no longer changes of their own. The list is kept as the record of what the audit found.

The owner queued six follow-up changes, in this order. Each is proposed on its own after the one before it merges, and each adds its rules to `frontend-design-system`. The audit findings each will carry (paths under `src/frontend/src/`):

1. **Shared Components.**
   - One problem panel: ten CSS copies and two behaviours (`features/catalog/CatalogProblem.vue`, `features/collection/CollectionProblem.vue`, `features/decks/DeckProblem.vue`, `features/playtest/PlaytestProblem.vue`, `features/glossary/GlossaryProblem.vue`, `features/catalog/rules-support/RulesSupportProblem.vue`, and inline in the admin, catalog list, and glossary list views).
   - One dialog shell and one confirm dialog: six shells on two backgrounds, three confirm components (`CollectionDeleteDialog.vue`, `DeckConfirmDialog.vue`, `AdminConfirmDialog.vue`), and a browser prompt in `features/accounts/SettingsView.vue`; adds `--surface-overlay`.
   - One segmented control: five copies (`app/ThemeControl.vue`, `CatalogListContext.vue`, `CollectionCardForm.vue`, `CollectionListView.vue`, `DeckCanvas.vue`), plus a rule for when bare radios or a select fit instead; the 40 pixel controls rise to `--control-height`.
   - One badge with tones: about fourteen styles. One card image with a placeholder and an error state. One page header with one title size (the hero size leaks onto Decks, Collection, Playtest, and Settings). One pagination, one data table, one fact list, one stat tile, one panel surface, one empty state, one status line.
   - Button variants: a danger button, and separate busy and unavailable styles (today both are 75% opacity with a progress cursor, about 3.7:1 in the light palette); hover and active states.
   - Base line height on `body`; the refreshing-list fade (45% opacity today).
2. **Feedback And Safety.** A visible notice region fed by `shared/announcer.ts` (saves, deletes, and access redirects reach only a hidden live region today); a leave-page guard built on `shared/unsavedWork.ts`; a confirmation before leaving a live playtest, which needs a spec change to "Commander Playtester Experience".
3. **Shell And Navigation.** A phone menu (the header is four rows at 390 pixels); the active section on child routes; page titles from loaded data; the theme control and the API Docs link out of the main row; a wider layout for workspace pages; a signed-in home; the not-found page; two-column card grids on phones.
4. **Copy Sweep.** Title Case on every label, including strings the spec and browser tests quote; one verb each for retry, save, and dismiss; no ellipses on buttons; plain wording for implementation terms; operator detail behind a disclosure; one date and number formatter that follows the account locale; "Sign-In Required" spelled one way.
5. **Finish.** Loading placeholders and hover prefetch; favicon, touch icon, and web manifest; print styles, text wrapping, and a selection colour; a small icon set; right-sized emblem images; a search shortcut.
6. **Collection Search And Paging.** A name filter, facets, and paging for the collection list, with the API work it needs.

## Evidence

Each group below records its scoped runs as it closed; the last group records the whole-change gate.

### Group 2

Run on the build branch on 2026-12-05. Group 2 first passed with the nine feature directories still on the `pending` list; the counts below are from the last run on the build branch, after group 6 removed the list, so `foundations.test.ts` reads every style source:

- `pnpm --filter @grimoire/frontend exec vitest run src/app`: passed, 19 files and 1,105 tests. That includes `styleSources.test.ts` (96), `foundations.test.ts` (294), and `palette.test.ts` (205, with the added contrast pairs in both palettes).
- `pnpm run frontend:check`: passed (contract, lint, boundaries, type check, 63 test files and 1,839 tests, dev proxy, build, bundle budgets).
- No literal in `styles.css`, `src/frontend/src/app/*.vue`, or `src/frontend/src/shared/**` fell outside the snap table, and none moved past the limits.
- Before groups 3 to 5, `FOUNDATIONS_SCOPE=src/features` failed for 59 of the 68 feature components (59 on literals, 8 of them also on breakpoints), as expected. Every value it reported was one the snap table or Listed Larger Moves covers; it reported no keyword or function the allowed literals would need to gain.

### Group 3

Run on branch `change/formalize-ui-design/b` on 2026-12-05, after converting the 22 components with a style block under `src/frontend/src/features/catalog/**` and `src/frontend/src/features/glossary/**` (328 declarations and media conditions):

- `FOUNDATIONS_SCOPE=src/features/catalog,src/features/glossary pnpm --filter @grimoire/frontend exec vitest run src/app/foundations.test.ts`: passed, 153 tests.
- `pnpm run frontend:check`: passed (63 test files and 1,649 tests, build, bundle budgets).
- No literal fell outside the snap table, so nothing was left unconverted and no snap was reported.
- Listed Larger Moves applied: `CatalogFiltersDialog.vue` `clamp(1rem, 4vw, 1.75rem)` → `--pad-overlay`; `CatalogImageDialog.vue` `clamp(1rem, 4vw, 1.5rem)` → `--pad-panel`; `rules-support/RulesSupportOverview.vue` `clamp(1rem, 3vw, 1.25rem)` → `--pad-panel`. No other move passes the limits; the largest single-edge moves are 1.6 pixels (for example 0.6rem → `--space-sm`, 0.9rem → `--space-lg`, and 1.5rem type → `--type-xl`), and 0.06em tracking → `--tracking-caps` sits at the 0.02em limit.
- Breakpoints: `768px` and `max-width: 767px` became `48rem` conditions, and `40rem` to `59.99rem` became `(width >= 40rem) and (width < 60rem)`; the rest kept their values in range syntax.

### Group 4

Run on branch `change/formalize-ui-design/c` on 2026-12-05:

- `FOUNDATIONS_SCOPE=src/features/collection,src/features/decks pnpm --filter @grimoire/frontend exec vitest run src/app/foundations.test.ts`: passed, 153 tests.
- `pnpm run frontend:check`: passed (63 test files and 1,649 tests, build, bundle budgets). `pnpm check:naming`: no hits.
- 22 of the 23 component files changed, inside their style blocks only. Every literal was in the snap table and within the limits; no snap was reported. The two `(min-width: 48rem)` conditions became `(width >= 48rem)`. `min-height: 2.5rem` (six uses) and `max-width: 58ch` (one) are not exact matches and stay.
- The local entry-control copies and their invalid rules left `CollectionCardForm.vue`, `DeckFormView.vue`, `DeckSearchPanel.vue`, and `DeckImportPanel.vue`; none had a local hover rule. After the snap each copy equalled the global rule, declaration for declaration, so nothing was kept as an override. `resize: vertical` stays on the textareas, and the two deck list boxes keep `font-family: var(--font-mono)`.
- The deck import panel's list box shows the body size, not the browser's default textarea size. That size change arrived with group 2's widened global rule, not with this group.
- Five controls now show the global hover border, which their local copies used to suppress: the `DeckFormView.vue` name input and its notes and import textareas, the `DeckImportPanel.vue` textarea, and the `DeckSearchPanel.vue` quantity input.

### Group 5

Run on `change/formalize-ui-design/d` on 2026-12-05:

- `FOUNDATIONS_SCOPE=src/features/accounts,src/features/admin,src/features/analytics,src/features/home,src/features/playtest pnpm --filter @grimoire/frontend exec vitest run src/app/foundations.test.ts`: passed, 151 tests.
- `pnpm run frontend:check`: passed (63 test files and 1,649 tests, build, bundle budgets). `pnpm check:naming`: no hits.
- Fifteen components changed. The six account views and `AnalyticsMovementTable.vue` have no style block. The five directories hold no `@media` rule.
- Every literal was one the snap table lists and none moved past the limits: no reported snap. Exact-match sizes: of four `min-height: 2.75rem`, two converted and two were removed with the entry-control copies; two `max-width: 60ch` converted.
- Entry controls: the local copy in `AdminConsoleView.vue` (`.control-card input`, with its hover and invalid rules) keeps only `width: 100%`; the one in `PlaytestActions.vue` (`.choice-field input[type="number"]`, which had no hover or invalid rule) keeps only `max-width: 10rem`. Each copy's other declarations equal the global rule once its `0.6rem 0.8rem` padding is snapped, so no local override stays. Neither file sets a border colour on these controls any more, so the global invalid rule and its hover exclusion apply. The playtest number field now shows the hover border and the invalid border, as the defect fix intends.

### Group 6

Run on the build branch on 2026-12-05:

- The `pending` list and `FOUNDATIONS_SCOPE` are gone from `foundations.test.ts`. It passes over `styles.css` and all 74 components (63 of them have a style block), with no skips (the Group 2 counts above are this run). No real style failed after the stricter factor and fallback rules of review round 2.
- `expectControlBaseline(page)` is in `src/frontend/e2e/support/fixtures.ts`, and `expectAxeClean` calls it after the accessibility analysis; no test file changed. The font size and tint checks read the page once. The hover check moves the pointer to the centre of each invalid entry control that is the top element there, without scrolling, compares all four border colours with the resolved `--danger`, and then moves the pointer to the top left corner.
- Accessibility-checked states that show an invalid entry control: the sign-in email after a refused address (`accounts.e2e.ts` and `authorize-continue.e2e.ts`), the admin product access email (`admin-analytics.e2e.ts`), the admin import file path (the `import field errors` row of `accessibility-matrix.e2e.ts`), and the too-long search on the catalog list (`catalog-states.e2e.ts`) and the glossary list (`glossary-accessibility.e2e.ts`).
- Accessibility-checked states that show a choice control: every one, through the theme radios in the header; the glossary kind radios and the playtest choice rows add more.
- The e2e support code is type checked by `pnpm run frontend:check` (its `typecheck` step runs `tsc --noEmit -p tsconfig.e2e.json`) and linted by its `lint` step. The browser run is task 6.3.
- Task 6.3: `pnpm run frontend:check` passed in the whole-change gate (64 test files, 1,914 tests), and the Playwright suite passed in the disposable stack (873 passed, 1 skipped, both projects). A separate run of `accounts.e2e.ts`, `catalog-states.e2e.ts`, and `glossary-accessibility.e2e.ts` with a temporary marker in the hover step (removed afterwards, never committed) showed the invalid-on-hover check executing in both projects: on the sign-in email, the catalog search, and the glossary search, the same five times at 390 and at 1440 pixels.

### Group 7

Run on branch `change/formalize-ui-design/e` on 2026-12-05, cut from the build branch after group 2, with the nine feature directories still on the `pending` list:

- `designSystemGuide.test.ts` was written first and failed with no guide to read. With the guide it passes (74 tests: one per token, plus the row form, the reverse direction, and the two tables). A changed value, a missing row, an extra row, an extra literal, and a missing font each fail it, and the token failures name the token.
- `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm check:naming`: passed.
- `pnpm --filter @grimoire/frontend exec vitest run src/app`: passed, 20 files and 1,032 tests.
- `pnpm run frontend:check`: passed (contract, lint, boundaries, type check, 64 test files and 1,766 tests, dev proxy, build, bundle budgets).
- `git diff --check`: clean.
- The guide's token tables were generated from the foundations block, so each value is the block's text. Its Allowed Literals table has one row per key of `allowedLiterals` in the constant's order, with `None` for an empty list; the test reads the first cell without its code marks, in lower case, as the key.
- Each convention the guide says the app follows was read in the code on this branch. Statements about tokens in feature components (panel padding, measure, the one entry-control look) describe the build branch once groups 3 to 5 merge; on this branch those components still hold the literals the snap table maps to those tokens.
- Three of the design's audit findings did not hold in the code and were written as the code has them: four detail views already put the loaded item's name in the document title; the admin titles share the smaller title size; and the app already has a favicon and touch icon, so the guide lists no gap for them.

### Group 8: Screenshot Comparison

Captured on 2026-12-05 from the build branch in the disposable test stack with the temporary capture script (never committed): 27 screens at 390 and 1440 pixels in both colour schemes, 108 images (the capture script takes 19 screens plus eight signed-in views, which cover the audited screens), each compared with its baseline from `main` at `d1a01b2b` by size, by pixel difference, and by eye on side-by-side pairs.

- Every page keeps its structure, colours, and type. Page heights move by 0 to 15 pixels on most screens. The largest is the signed-in rules support overview at 1440 pixels, 35 pixels taller over a 5,114 pixel page: its panels take `--pad-panel` (a Listed Larger Move), so some blocker links wrap one line earlier.
- At 390 pixels the header is about 8 pixels taller, from the navigation gap snaps.
- One difference the snap table explains but that reads worse: at 390 pixels the analytics tables break one more word. The header "Snapshot" now breaks before its last letter, and one price breaks before its last digit; another price already broke that way on `main`. The cells set `overflow-wrap: anywhere`, so the table was already at its limit, and the table-head size moving from 0.85rem to `--type-sm` (0.4 pixels) tipped it. It is left as is: the cause is the table's wrapping rule, which belongs with the shared data table a later change builds (Later Changes).
- The defect fixes show as planned: the deck list boxes use the body size, and untinted choice controls take the accent.

### Group 8: Whole-Change Gate

Run on the build branch at `9178b5aa` on 2026-12-05, with `main` merged in (already up to date):

- `pnpm validate`: passed, 23m48s. Lane `dotnet` passed (its test summary: 7,216 tests, none failed, 12 skipped), lane `frontend` passed (873 browser tests passed, 1 skipped), lane `stack` passed.
- A first run the same day failed in lane `dotnet` on one integration test (`System.TimeoutException: worker-a did not check in`) while parallel build work loaded the machine; lanes `frontend` and `stack` passed. No file changed between the two runs, and the second run was on a quiet machine.
- `pnpm check:naming`: no hits. `pnpm check:write-set`: 78 committed changed paths inside the declared set (79 after the later document commits, checked again).
- The guide test now holds 75 tests (one was added by the guide review), and `vitest run src/app` passes with 20 files and 1,180 tests.
- Commits after this run change only this change's documents and one sentence of record 0008; `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check` were run again on them.

## Plan Review Evidence

| Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- |
| 1 (2026-12-05) | Independent plan reviewer (fresh subagent, read-only) | Seven: the allowed-literal rule passed font families, easings, size keywords, and fallbacks; it rejected the `max()` page padding; three panel clamps and 0.7rem had no snap within the limit; the invalid border was lost on hover; six trunk merges each needed the full gate; one decision record could not hold two current states or link an unarchived spec; the spec made the guide the authority for allowed literals and fonts | Per-property allowed lists stated in the spec and held as test constants; math functions take unitless factors; Listed Larger Moves and 0.7rem added; hover excludes invalid controls, with a browser check; one build branch and one trunk merge; records 0007 and 0008; the guide mirrors the spec. Also: `--type-` prefix for size tokens, `--weight-semibold` and `--leading-relaxed` added, `--space-page` dropped, `(width <= 34rem)` kept, scoped test run, guide read with `node:fs`, Purpose and record links written at archive |
| 2 (2026-12-05) | Second independent reviewer (fresh subagent, read-only); confirmed the round 1 fixes against the code | Four: Known Gaps named unproposed changes; the hover and tint checks had no file in the write set; the spec's allowed literals were narrower than the design's; the font family check had no task | Known Gaps state absences only; both checks are generic helpers in `fixtures.ts`; the spec lists the full literal classes; task 2.2 owns the font check. Also: constants in `styleSources.ts`, local custom properties rejected, authority map delta, record 0007 links 0003 |
| 3 (2026-12-05) | Third independent reviewer (fresh subagent, read-only); confirmed the round 2 fixes | None. "No further material findings" | Five minor points taken: local custom properties fail outright; the hover check runs after the accessibility analysis, skips covered controls, and compares with the danger colour; the guide tables follow the exported constants; one filled action per view goes to record 0008 pending the owner; proposal wording aligned |

## Implementation Review

Each review round is recorded as it closes.

| Group | Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- | --- |
| 2 | 1 (2026-12-05) | Independent reviewer | Two: a literal passed inside a math function; a width condition with nested parentheses was skipped | Both fixed. Minors 1 and 3 to 7 taken; minor 2 (animation longhands, container queries: none exist today) left to the design owner |
| 2 | 2 (2026-12-05) | Confirmation pass | One: a factor still scaled a hairline inside a group or function | Fixed here: a multiplied or divided term is walked at any depth and may hold only tokens, percentages, `0`, and unitless numbers; a fallback must be a `var()` reference |
| 3 | 1 (2026-12-05) | Independent reviewer, with a scripted check of 320 values and 8 breakpoints | None | None |
| 4 | 1 (2026-12-05) | Independent reviewer, with a scripted check of 335 values | None | Two evidence wording fixes: the import list box's size change arrived with group 2; five controls gained the global hover border |
| 5 | 1 (2026-12-05) | Independent reviewer, with a scripted check of 250 values | None | Two evidence wording fixes: the playtest number field shows the hover and invalid borders; two of the four `min-height: 2.75rem` converted and two were removed |
| 7 | 1 (2026-12-05) | Independent reviewer | Five: owner-decision attribution in Voice And Copy; a false reason and unproposed scope in record 0008; a requirement in record 0008; a false title-size gap; a false tint statement | All fixed. Minors taken; guide test hardened |
| 2 and 7 | Closure (2026-12-05) | Whole-change reviewer | None: the fixes to both groups' findings were read in the code and the guide | None |
| 6 and whole change | 1 (2026-12-05) | Independent whole-change reviewer (tier T1, one fresh reviewer) | One: the status line in `tasks.md` was stale | Fixed. Minors taken: the hover check was shown to execute in both browser projects; stale lead-ins, the proposal status, and the screen count wording corrected; the proposal's Impact points to the extra visible differences; three token role texts aligned with the guide. Left as is: the tint check's `auto` test, lower-case-only token names, and animation longhands and container queries (none exist today) |
| Whole change | 2 (2026-12-05) | Confirmation pass over the fixes | None. No further material findings | Four wording minors taken |
