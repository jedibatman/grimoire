## ADDED Requirements

### Requirement: Action Notice Placement And Look
The browser application SHALL show action notices in one stack that the shell renders outside the routed view, fixed to the bottom-right of the viewport from 48rem and to the bottom-centre below it, above the header and menus and below the skip link. A notice SHALL have one of two tones (success or failure), named by its words and marked by a palette stripe. The stack MUST show at most three timed notices and MUST NOT remove a notice that stays. No control in a notice may be a filled button.

#### Scenario: Keep a notice across a redirect
- **WHEN** a notice is raised and the router then replaces the current route
- **THEN** the notice is visible on the page the redirect lands on

#### Scenario: Place the stack by viewport width
- **WHEN** Playwright shows a notice at 1440 pixels and at 390 pixels
- **THEN** the notice sits at the bottom-right at 1440 pixels and spans the bottom-centre at 390 pixels, and the document is no wider than the viewport

#### Scenario: Cap the timed notices at three
- **WHEN** a fourth timed notice is raised while three timed notices show
- **THEN** the oldest timed notice is removed and three timed notices show

#### Scenario: Never remove a notice that stays
- **WHEN** four failure notices are raised, and then four success notices
- **THEN** all four failure notices are still shown, and the stack scrolls inside the viewport instead of covering the page

### Requirement: Action Notice Timing And Dismissal
A success notice SHALL leave after 5 seconds, or 10 with a link. A failure, a notice with Undo, and a success marked to stay MUST stay until dismissed, replaced, or withdrawn by a user change or by the action that raised it. Timers MUST stop while the pointer or focus is on the stack, the document is hidden, or a dialog is open, and restart in full after. Every notice MUST have Dismiss, and Escape MUST dismiss the focused one. A repeated or same-keyed notice MUST replace the one showing.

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
