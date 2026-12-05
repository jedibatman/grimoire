## Why

Grimoire's interface has a coherent look, but only its colours are written down and enforced. An audit on 2026-12-05 (three code reviews and screenshots of 23 screens at 390 and 1440 pixels in both colour schemes) found 25 font sizes, 12 radii, 28 gap values, and 46 padding values written as literals across `src/frontend/src/app/styles.css` and 63 component style blocks. It also found ten or so interface patterns copied between features and drifting apart, and no document that says what the interface should look like, how it should read, or why.

The values cluster tightly: a set of about 70 named tokens covers them with moves of two pixels or less, apart from three panel paddings the design lists. That makes this the cheap moment to name the scales, enforce them the way the palette is enforced, and write the design down, before more features copy the drift.

**Status: drafted 2026-12-05; plan approved 2026-12-05; built on `change/formalize-ui-design/a`; merge and archive pending.**

## What Changes

- **A design system guide** at `docs/design/design-system.md`: design principles, visual direction, the foundation tokens, layout, the component conventions the app follows today, interaction rules, voice and copy rules, and a list of where the app does not yet follow the guide. `AGENTS.md`, `docs/README.md`, and the README's documentation table point to it. Decision records 0007 and 0008 hold the owner's choices behind it.
- **Foundation tokens** in one marked block of `styles.css` for type size, weight, line height, tracking, font family, spacing, radius, elevation, motion, layering, focus ring, stripe width, breakpoints, and the shared sizes (design, Global Constraints).
- **Every governed style value uses a token.** `styles.css` and every component style block are converted. Existing literals snap to the nearest token; no snap moves an edge more than two pixels unless the design lists it.
- **A frontend test enforces the tokens**, the way `palette.test.ts` enforces colour: a literal in a governed property fails, a width breakpoint outside the documented set fails, and a token missing from the guide (or the reverse) fails. The allowed tokens are read from the marked blocks, never from a pinned list.
- **Four CSS-only defects are fixed:**
  - Text, number, and multi-line inputs take one global look. Six local copies go, and the deck list box that rendered below 16 pixels (which makes iOS zoom the page) inherits the page's font size and keeps a monospace face. An invalid control also keeps its border on hover.
  - Checkboxes and radio buttons take their tint from the palette instead of the browser's blue in four places.
  - Width breakpoints use `rem` and range syntax only.
  - `Inter`, which the app names but never loads, leaves the font stack; the system font is the stated body face.
- **The palette contrast test covers pairs the app uses but did not test** (accent as text; status text on raised and sunken surfaces).

Nothing else about behaviour, routes, copy, components, bundles, or dependencies changes. Follow-up changes, listed in the design under Later Changes (the owner replaced the first queue on 2026-12-05), carry the audit's other findings.

## Capabilities

### New Capabilities

- `frontend-design-system`: the browser application's design foundations: named tokens for every governed style value, their enforcement, the design system guide that documents them, and the baseline look of shared form controls.

### Modified Capabilities

- `current-state-documentation`: the documentation authority map gains `docs/design/**` as the owner of interface design conventions and the documented foundation tokens.

`vue-frontend-application` keeps its requirements; "Accessible Responsive Baseline" is unchanged.

## Impact

- **Files:** `src/frontend/src/app/styles.css`, `palette.test.ts`, four new files beside them, the `<style>` block of up to 63 `.vue` files, helpers in `src/frontend/e2e/support/fixtures.ts`, `docs/design/design-system.md`, `docs/decisions/0007-frontend-design-system.md`, `docs/decisions/0008-interface-copy-conventions.md`, and the index files that list them (`write-set.json`).
- **Visible changes:** the four defect fixes above, plus snaps of two pixels or less and three listed panel paddings that move four to six pixels (design, Snap Rules). The design's Evidence section holds the before-and-after screenshot comparison and the other visible differences it found: the shared hover and invalid borders on five deck controls and the playtest number field, one more word break in the analytics tables at 390 pixels, a header about 8 pixels taller at 390 pixels, and a rules support overview 35 pixels taller at 1440 pixels.
- **Coordination:** no path overlaps the `building` change `track-and-shorten-validation` or the `planned` change `clone-migrated-test-databases`, except the shared `docs/development/development.md`, which this change does not edit. Component files are declared `shared`, because the edits stay inside style blocks.
- **Not in scope:** new or merged components, a danger button, busy and unavailable button styles, base line height, 44 pixel control heights, visible save and delete notices, leave-page guards, navigation, copy and casing sweeps, loading placeholders, icons, and collection search (design, Later Changes).
