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

### Requirement: Action Notice Placement And Look
The browser application SHALL show action notices in one stack that the shell renders outside the routed view, fixed to the bottom-right of the viewport from 48rem and to the bottom-centre below it, above the header and menus and below the skip link. While the bottom navigation bar shows, the stack SHALL sit above the bar and MUST NOT cover any part of it. A notice SHALL have one of three tones (success, warning, or failure), named by its words and marked by a palette stripe: the success color, the warning color, or the danger color. The stack MUST show at most three timed notices and MUST NOT remove a notice that stays. No control in a notice may be a filled button.

#### Scenario: Keep a notice across a redirect
- **WHEN** a notice is raised and the router then replaces the current route
- **THEN** the notice is visible on the page the redirect lands on

#### Scenario: Place the stack by viewport width
- **WHEN** Playwright shows a notice at 1440 pixels and at 390 pixels
- **THEN** the notice sits at the bottom-right at 1440 pixels and spans the bottom-centre at 390 pixels, and the document is no wider than the viewport

#### Scenario: Keep the stack above the bottom bar
- **WHEN** Playwright shows a notice to a signed-in user at 390 pixels
- **THEN** the notice's bottom edge is at or above the bar's top edge, and every link in the bar can be pressed

#### Scenario: Cap the timed notices at three
- **WHEN** a fourth timed notice is raised while three timed notices show
- **THEN** the oldest timed notice is removed and three timed notices show

#### Scenario: Mark a warning
- **WHEN** a warning notice is raised
- **THEN** its stripe is the palette's warning color, its words say what to watch for, and it is not counted among the timed notices

#### Scenario: Never remove a notice that stays
- **WHEN** four failure notices are raised, and then four success notices
- **THEN** all four failure notices are still shown, and the stack scrolls inside the viewport instead of covering the page

### Requirement: Action Notice Timing And Dismissal
A success notice SHALL leave after 5 seconds, or 10 with a link. A failure, a warning, a notice with Undo, and a success marked to stay MUST stay until dismissed, replaced, or withdrawn by a user change or by the action that raised it. Timers MUST stop while the pointer or focus is on the stack, the document is hidden, or a dialog is open, and restart in full after. Every notice MUST have Dismiss, and Escape MUST dismiss the focused one. A repeated or same-keyed notice MUST replace the one showing.

#### Scenario: Dismiss a success by itself
- **WHEN** a success notice with no action has shown for 5 seconds with the pointer and focus elsewhere
- **THEN** the notice is removed

#### Scenario: Hold a notice under the pointer or focus
- **WHEN** the pointer is over the stack, or focus is inside it, for longer than a notice's lifetime
- **THEN** no notice is removed, and each timed notice starts its full lifetime again once the pointer and focus have left

#### Scenario: Hold a notice under an open dialog or a hidden document
- **WHEN** a dialog is open or the document is hidden for any part of a timed notice's lifetime, or when the notice is raised
- **THEN** the notice is still shown when the dialog closes and the document is visible, and only then does its full lifetime start again

#### Scenario: Keep a notice with Undo until dismissed
- **WHEN** a notice with Undo has shown for longer than 10 seconds
- **THEN** it is still shown, and Undo can be reached and pressed by keyboard alone

#### Scenario: Dismiss with Escape
- **WHEN** focus is on a control inside a notice and the reader presses Escape
- **THEN** that notice is removed and no other notice is

#### Scenario: Keep a failure until dismissed
- **WHEN** a failure notice has shown for longer than 10 seconds
- **THEN** it is still shown, and pressing its Dismiss button removes it

#### Scenario: Keep a warning until dismissed
- **WHEN** a warning notice has shown for longer than 10 seconds
- **THEN** it is still shown, and pressing its Dismiss button removes it

#### Scenario: Replace a repeated notice
- **WHEN** a notice is raised with the same key as a showing notice, or with the same tone and text and no key
- **THEN** one notice shows for it, as the newest, with a fresh timer

### Requirement: Action Notice Accessibility
Each notice MUST be spoken exactly once, through the application's polite live region, and the stack MUST NOT be a live region. The stack SHALL be a named region that is absent while empty. A notice MUST NOT take focus when it appears, and removing the notice that holds focus MUST move focus to another notice, else to where focus came from, else to the view's heading. Notice motion MUST run only for a reader who has not asked for reduced motion.

#### Scenario: Speak a notice once
- **WHEN** a notice is raised
- **THEN** the polite live region's text is set to the message once, with a sentence naming the action when the notice carries one, and no element of the stack has a live-region role or `aria-live`

#### Scenario: Keep focus when a notice arrives and when it leaves
- **WHEN** a notice appears while a control has focus, and later a keyboard user dismisses the only notice from its Dismiss button
- **THEN** focus does not move when the notice appears, and after the dismissal focus is on the element it came from, or on the view's heading when that element is gone

#### Scenario: Pass the accessibility checks with a notice showing
- **WHEN** Playwright renders a state that shows a success notice with an action, and a state that shows a failure notice, at 390 and 1440 pixels in both colour schemes
- **THEN** axe reports no serious or critical finding, every control in the notice is reachable by keyboard with a visible focus ring, and a control focused at the bottom of the page is not hidden by the stack

#### Scenario: Respect reduced motion
- **WHEN** the reader has asked for reduced motion
- **THEN** a notice appears and leaves without a transition

### Requirement: Bottom Navigation Bar Layout
At and below the narrow breakpoint (34rem) the browser application SHALL lay out a signed-in user's primary links as a bar fixed to the bottom of the viewport, on the header's stacking layer, below menus and action notices. The bar SHALL give each link an equal share of its width, whether it holds three links or four. Each link SHALL be at least as tall as a foundation size token of at least 44 CSS pixels, and the bar SHALL keep its links clear of the device's bottom safe-area inset. A label too long for its share MUST break inside it and MUST NOT widen the bar. The shell SHALL measure the bar's real height, and while the bar shows the page's bottom padding MUST equal that height and its bottom scroll padding MUST be at least that height. While the bar does not show, the bar MUST add nothing to either. The design system guide SHALL describe the header, the account menu, and the bar in one navigation section.

#### Scenario: Size the bar's links for touch
- **WHEN** Playwright renders a signed-in page at 390 pixels
- **THEN** every link in the bar is at least 44 pixels tall and the bar spans the viewport's width

#### Scenario: Share the bar among three links
- **WHEN** a signed-in user without the analytics capability opens any page at 390 pixels
- **THEN** the bar holds three links of equal width that together span the viewport

#### Scenario: End the page clear of the bar
- **WHEN** Playwright scrolls a signed-in page at 390 pixels to its end
- **THEN** the footer's last line is above the bar's top edge

#### Scenario: Leave wider layouts alone
- **WHEN** Playwright renders a signed-in page at 1440 pixels, or a signed-out page at 390 pixels
- **THEN** no element is fixed to the bottom of the viewport and the page has no added bottom padding

#### Scenario: Grow with the reader's text size
- **WHEN** Playwright renders a signed-in page at 390 pixels with the root font size at 200%
- **THEN** the bar's content is no wider than the bar (its scroll width is no more than its client width), and the page's bottom padding equals the bar's measured height
