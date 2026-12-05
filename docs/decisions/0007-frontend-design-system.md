# 0007. Frontend Design System

- Status: Accepted
- Current state: Current
- Date: 2026-12-05
- Related: [decision record 0003](0003-vue-frontend.md), [Vue 3 Strict-TypeScript Application](../../openspec/specs/vue-frontend-application/spec.md#requirement-vue-3-strict-typescript-application), [Accessible Responsive Baseline](../../openspec/specs/vue-frontend-application/spec.md#requirement-accessible-responsive-baseline), [Governed Style Values Use Tokens](../../openspec/specs/frontend-design-system/spec.md#requirement-governed-style-values-use-tokens), [formalize-ui-design archive](../../openspec/changes/archive/2026-12-05-formalize-ui-design/design.md)

## Context

[Decision record 0003](0003-vue-frontend.md) chose Vue and, at bootstrap, app-owned CSS tokens for styling. It left styling and component libraries to be added only when a workflow showed the need. This record extends that choice now that the app has grown.

By the time of this decision the app had a coherent look, but only its colours were tokens with a test behind them. Every other value was a literal: a review on 2026-12-05 counted 25 font sizes, 12 radii, 28 gap values, and 46 padding values across the global style sheet and the style blocks of 63 components. The values clustered tightly. About 70 names covered them with moves of two pixels or less.

The font stack named Inter first, and nothing loaded it. Readers without Inter installed, the owner included, already saw their system font.

The project has one maintainer, no component library, and no CSS preprocessor.

## Decision

Grimoire keeps hand-written CSS on native HTML elements and enforces its design values as tokens.

- **Tokens, defined once.** Type size, weight, line height, letter spacing, font family, spacing, radius, shadow, motion, layer, focus ring, and breakpoint values are named foundation tokens in one marked block of the global style sheet, beside the palette blocks.
- **Enforced by a test.** A frontend test reads every style sheet and component style block and fails on a literal in a governed property, on a width breakpoint outside the tokens, and on a font family nothing provides. It reads the allowed tokens from the styles, so a new token needs no second list.
- **Documented in one guide.** `docs/design/design-system.md` lists every token and the conventions around them, and a test fails when the guide and the styles differ.
- **The system font is the body face.** The font family tokens name the reader's system interface font for body text and controls, Georgia for display headings, and the system monospace face for pasted lists. The app ships no font file.

**Alternatives considered.**
- *A component library, styled or headless.* It would bring its own markup, focus handling, and release cadence for patterns the app already builds on native `dialog`, radio groups, and `details`. No workflow has yet needed behaviour those elements cannot give, which is the bar record 0003 set.
- *A utility-class framework.* It would replace the tokens with a second vocabulary and rewrite every template for no change the owner would see.
- *A CSS preprocessor or a lint plugin for the check.* Either is a new styling dependency. A small text-based check in the existing test runner does the same job the palette test already does for colour.
- *Extend the palette test's pinned list of token names.* Every new token would need two edits, and a pinned list drifts.
- *Ship a web font.* It costs a download and a layout shift on first paint, for a body face most readers would not tell from their system font. Georgia already gives the headings their character.

## Consequences

- A governed style value is a token or one of a short list of allowed literals. A contributor who needs a new value adds a token to the foundations block and the guide together.
- The conversion kept the look: existing literals moved to the nearest token, within two pixels apart from three panel paddings. The entry-control fixes are the visible exceptions.
- Layout sizes (widths, heights, grid templates) stay free. The check does not cover them, or styles set from script.
- The check is text-based. It fails on CSS it cannot parse instead of passing over it.
- Tokens alone do not merge the patterns that features copied from one another. Shared components are separate work, and the guide lists the copies as gaps until then.
- No styling or component dependency was added. Record 0003's rule still holds: one is added only when an implemented workflow shows the need.

## Reassessment Trigger

Revisit this decision when a workflow needs an interaction native elements do not provide accessibly, such as a combobox with typeahead or a drag-and-drop list.
