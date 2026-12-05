# frontend-design-system Specification

## Purpose
Define the browser application's design foundations: the named tokens for type, spacing, radius, elevation, motion, layers, and focus, the rule that governed style values use them, the shared look of form controls, and the design guide that documents them.

## Requirements
### Requirement: Foundation Tokens Defined Once
The browser application SHALL define its type sizes, font weights, line heights, letter spacing, font families, spacing, radii, shadows, motion, stacking layers, focus ring, and border stripe widths once, as named foundation tokens that do not vary by colour scheme. The frontend check MUST read the allowed tokens from the styles themselves.

#### Scenario: Accept a new token without editing the check
- **WHEN** a contributor adds a token to the foundation tokens and the guide, and uses it in a component style
- **THEN** the frontend check passes without a change to any list of allowed token names

### Requirement: Governed Style Values Use Tokens
Every font, spacing, radius, shadow, motion, stacking, outline, and border-width value in the application's style sheets and component style blocks MUST come from the foundation tokens or from the allowed literals: zero; the global keywords; the hairlines `1px`, `-1px`, and `2px` in border, outline, gap, and margin values; percentages in spacing and radius values; and the non-numeric keywords the check lists per property (off and automatic values, border and outline styles, `currentColor`, and property names in a transition). Math functions MAY combine tokens, percentages, and unitless factors. A font family or a timing function MUST come from a token. The frontend check MUST fail on any other number, length, time, font family, or timing function.

#### Scenario: Reject a literal size
- **WHEN** a component style sets a font size, padding, margin, gap, radius, shadow, transition, or stacking order to a literal length, number, or time that is not an allowed literal
- **THEN** the frontend check fails and names the file

#### Scenario: Reject a literal font family or easing
- **WHEN** a style names a font family or a timing function directly, or hides a literal in a token reference's fallback
- **THEN** the frontend check fails and names the file

#### Scenario: Reject an undefined token
- **WHEN** a style reads a token that neither the palette nor the foundation tokens define and that has no fallback value
- **THEN** the frontend check fails and names the token

### Requirement: Documented Width Breakpoints
Layouts SHALL change at the documented width breakpoints only. Every width condition in the application's styles MUST use `rem` units, range syntax, and one of the breakpoint values the foundation tokens name, so that every layout follows the reader's font-size setting the same way.

#### Scenario: Reject an undocumented breakpoint
- **WHEN** a style adds a width condition in pixels, in `min-width` or `max-width` form, or at a value the foundation tokens do not name
- **THEN** the frontend check fails and names the file

### Requirement: Design System Guide Matches The Tokens
The repository SHALL hold one design system guide that states the application's design principles, visual direction, foundations, layout, component conventions, interaction rules, and voice and copy rules, and that lists where the application does not yet follow it. The guide MUST list every foundation token with its value, and MUST repeat the allowed literals and system fonts the check holds. The frontend check MUST fail when a foundation token is missing from the guide, when the guide lists a token the styles do not define, when the two values differ, or when the guide's allowed literals or system fonts differ from the check's.

#### Scenario: Catch a token the guide omits
- **WHEN** a contributor adds or changes a foundation token without updating the guide
- **THEN** the frontend check fails and names the token

### Requirement: Shared Form Control Baseline
Every text, search, email, number, and multi-line entry control and every select SHALL share one look defined once: an inherited font size of at least 16 CSS pixels, the control border, and an invalid state that stays marked while the pointer is over the control. A control for pasted lists MAY use the monospace family. Every checkbox and radio button SHALL take its tint from the palette.

#### Scenario: Keep entry text readable on a phone
- **WHEN** Playwright renders any accessibility-checked state at 390 pixels
- **THEN** every visible text entry control and select has a computed font size of at least 16 pixels

#### Scenario: Keep the invalid mark on hover
- **WHEN** the pointer is over an entry control marked invalid
- **THEN** the control still shows its invalid border

#### Scenario: Tint choice controls from the palette
- **WHEN** a page shows a checkbox or radio button whose component sets no tint of its own
- **THEN** its tint is the palette's accent colour, not the browser's default

### Requirement: System Body Typeface
The application's body text SHALL use the reader's system interface font. Its font family tokens MUST name only generic families, fonts the application's own styles load, and these system fonts: `-apple-system`, `BlinkMacSystemFont`, `Segoe UI`, `Georgia`, `Times New Roman`, `SFMono-Regular`, `Menlo`, and `Consolas`.

#### Scenario: Name no font the application does not load
- **WHEN** a font family token names a family that is not generic, is not one of the listed system fonts, and that no `@font-face` rule in the application's styles loads
- **THEN** the frontend check fails and names the family
