## ADDED Requirements

### Requirement: Navigation Test Waits Exclude Cold View Loads
A frontend component test that reaches a lazy route through a navigation it does not await, meaning a user event or a redirect the page makes on its own, followed by a Testing Library wait, SHALL NOT need the cold load of that route's view to fit inside the wait. Its file SHALL load the view before its tests run, through the route's own `import()` loader, unless an earlier step of the same file already loads it. A navigation the test awaits, such as `await router.push(...)` or the first render's `router.isReady()`, needs no such load. The exemption follows the file's declared test order. Such a test SHALL NOT raise a wait's timeout to absorb module loading. Loading SHALL fail the test file when a named route does not exist or has no function component.

#### Scenario: Open a lazy route from the navigation on a loaded machine
- **WHEN** the full frontend Vitest suite runs while other processes keep every CPU busy, and the first test of a file clicks a navigation link into a lazy route
- **THEN** the routed view's heading appears within the default wait, because the file loaded the view before its tests ran

#### Scenario: Name a route that does not exist
- **WHEN** a test file asks to load the view of a route name that no feature declares
- **THEN** its setup fails and names the route
