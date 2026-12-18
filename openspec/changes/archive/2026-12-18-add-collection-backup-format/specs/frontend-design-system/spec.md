## MODIFIED Requirements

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
