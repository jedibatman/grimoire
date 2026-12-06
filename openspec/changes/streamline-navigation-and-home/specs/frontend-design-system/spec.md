## ADDED Requirements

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

## MODIFIED Requirements

### Requirement: Action Notice Placement And Look
The browser application SHALL show action notices in one stack that the shell renders outside the routed view, fixed to the bottom-right of the viewport from 48rem and to the bottom-centre below it, above the header and menus and below the skip link. While the bottom navigation bar shows, the stack SHALL sit above the bar and MUST NOT cover any part of it. A notice SHALL have one of two tones (success or failure), named by its words and marked by a palette stripe. The stack MUST show at most three timed notices and MUST NOT remove a notice that stays. No control in a notice may be a filled button.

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

#### Scenario: Never remove a notice that stays
- **WHEN** four failure notices are raised, and then four success notices
- **THEN** all four failure notices are still shown, and the stack scrolls inside the viewport instead of covering the page
