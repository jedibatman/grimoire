## MODIFIED Requirements

### Requirement: Accessible Responsive Baseline
Every application route, meaning every Vue Router route including the shell, home, catalog, and account routes, MUST be usable at 390-pixel and 1440-pixel viewports in both light and dark color schemes. Each route MUST have semantic landmarks, a logical heading hierarchy, keyboard operation, visible focus, labelled controls, and announced loading or error status. Automated browser checks MUST report no serious or critical axe findings on any tested state of any application route. The theme control MUST be keyboard operable, expose its current choice, and apply a stored light or dark choice before the first application render.

#### Scenario: Navigate with a keyboard
- **WHEN** a user traverses the shell, theme control, search control, filters, result links, pagination, print families, image dialog, and retry action using only the keyboard
- **THEN** focus remains visible and follows a logical order with no keyboard trap, and a closed dialog returns focus to its opener

#### Scenario: Validate responsive states
- **WHEN** Playwright renders each application route's available and unavailable states at 390 pixels and 1440 pixels in light and dark schemes
- **THEN** primary content and actions remain visible without unintended horizontal scrolling and axe reports no serious or critical finding

#### Scenario: Offer a select option wider than the playtest action form
- **WHEN** the playtest table at 390 pixels offers a select whose longest option label is wider than its action form
- **THEN** the select narrows to the form and the document is no wider than the viewport, whatever font the browser renders it in
