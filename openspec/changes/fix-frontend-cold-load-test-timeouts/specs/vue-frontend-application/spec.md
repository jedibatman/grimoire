## RENAMED Requirements

- FROM: `### Requirement: Navigation Test Waits Exclude Cold View Loads`
- TO: `### Requirement: Frontend Tests Load Lazy Modules Before Their Tests`

## MODIFIED Requirements

### Requirement: Frontend Tests Load Lazy Modules Before Their Tests
A frontend component test file SHALL load, before its tests run, every lazy module its tests render: each lazy route view, through the route's own `import()` loader, and each async slot component the app shell provides, through the loader the shell passes to `defineAsyncComponent`. This applies whether a test awaits the navigation that renders the module, such as `renderApp(...)`, `await router.push(...)`, or the first render's `router.isReady()`, or does not, such as a user event or a redirect the page makes on its own. No test that renders a lazy module SHALL need the module's cold load to fit inside a Testing Library wait or inside a Vitest test or hook time budget, and no such test SHALL raise a wait's timeout, its test timeout, or a hook timeout to absorb module loading. Tests of the loading helpers themselves are exempt. Loading SHALL fail the test file when a named route does not exist or has no function component.

#### Scenario: Open a lazy route from the navigation on a loaded machine
- **WHEN** the full frontend Vitest suite runs while other processes keep every CPU busy, and the first test of a file clicks a navigation link into a lazy route
- **THEN** the routed view's heading appears within the default wait, because the file loaded the view before its tests ran

#### Scenario: Render a large view first on a loaded machine
- **WHEN** the full frontend Vitest suite runs near load 100 on the development machine, and the first test of a file renders a lazy route view whose cold load takes seconds
- **THEN** the test finishes inside Vitest's default per-test budget, because the file loaded the view before its tests ran

#### Scenario: Reach a shell slot on a catalog page
- **WHEN** a test renders a catalog page inside the app shell and waits for a control one of the shell's async slot components renders
- **THEN** the control appears within the default wait, because the file loaded the shell's slot components before its tests ran

#### Scenario: Name a route that does not exist
- **WHEN** a test file asks to load the view of a route name that no feature declares
- **THEN** the file fails while Vitest collects it, and the error names the route
