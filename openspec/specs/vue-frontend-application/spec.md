# vue-frontend-application Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Vue 3 Strict-TypeScript Application
The target browser application SHALL use Vue 3 single-file components, Composition API, Vite, and strict TypeScript. Vue Router SHALL own navigation and shareable URL state, TanStack Query SHALL own server state, and transient presentation state SHALL remain component-local unless a later change establishes a cross-route need. The bootstrap SHALL NOT introduce a general global store.

#### Scenario: Reject an unsafe frontend build
- **WHEN** the frontend contains a TypeScript error, lint violation, or unsupported cross-feature import
- **THEN** the frontend validation command fails before producing a release bundle

#### Scenario: Preserve catalog URL state
- **WHEN** a user changes catalog search text or page and then refreshes or shares the URL
- **THEN** the router reconstructs the same query state and TanStack Query loads the corresponding server result

### Requirement: Generated Browser API Boundary
Browser transport types SHALL be generated from the target OpenAPI document and consumed through an app-owned API adapter. Feature components MUST NOT handwrite server DTOs, construct target API URLs directly, or import generated schema outside the frontend API boundary.

#### Scenario: Detect backend contract drift
- **WHEN** a target response schema changes without regenerating the browser contract
- **THEN** the contract-drift check fails

#### Scenario: Call through the adapter
- **WHEN** the catalog route requests data
- **THEN** it uses the app-owned generated-client adapter and exposes a typed success or Problem Details outcome to the component

### Requirement: Same-Origin Release and Fast Development Loop
The release Vue build SHALL emit fingerprinted assets beneath `/app-assets/` and be served by ASP.NET Core on the target origin, with API and health routes taking precedence over SPA fallback. The development server SHALL proxy those routes to ASP.NET Core and preserve direct route refresh. Fingerprinted assets MUST use immutable caching, while the HTML shell MUST permit revalidation.

#### Scenario: Refresh a client route in release mode
- **WHEN** a browser directly requests or refreshes the catalog client route on the ASP.NET Core origin
- **THEN** the server returns the Vue shell and the route renders without a 404

#### Scenario: Request an unknown API route
- **WHEN** a browser requests an unknown path beneath `/app-api/`
- **THEN** ASP.NET Core returns an API 404 and does not return the Vue shell

#### Scenario: Load a fingerprinted release asset
- **WHEN** the release shell references a generated JavaScript or CSS asset
- **THEN** its URL is beneath `/app-assets/` and ASP.NET Core serves it with immutable caching

### Requirement: Honest Catalog Bootstrap Experience
The Vue application SHALL provide responsive catalog list and detail routes that render loading, available, empty, absent, incompatible, not-ready, not-found, and unexpected-error states. Available results MUST use stable identifiers for navigation, direct detail refresh MUST work, and unavailable states MUST explain the local action required without presenting the stack probe as completed catalog migration.

#### Scenario: Render available catalog results
- **WHEN** the generated client returns a page of verified legacy catalog summaries
- **THEN** the route renders identifiable card results, current query state, pagination controls, and no claim that catalog migration is complete

#### Scenario: Refresh an available catalog detail
- **WHEN** a user opens a result by its stable identifier and directly refreshes the detail URL
- **THEN** the same bounded detail loads through the generated client without returning the application shell for an API failure

#### Scenario: Render a clean-database state
- **WHEN** the generated client returns the catalog-unavailable Problem Details for an absent legacy schema
- **THEN** the route renders an actionable local connection message rather than an empty successful catalog

#### Scenario: Recover from a request failure
- **WHEN** a catalog request fails transiently
- **THEN** the route exposes a keyboard-operable retry action and replaces the error state after a successful retry

### Requirement: Accessible Responsive Baseline
The application shell and catalog route MUST be usable at 390-pixel and 1440-pixel viewports with semantic landmarks, a logical heading hierarchy, keyboard operation, visible focus, labelled controls, and announced loading or error status. Automated browser checks MUST report no serious or critical axe findings on the tested states.

#### Scenario: Navigate with a keyboard
- **WHEN** a user traverses the shell, search control, result links, pagination, and retry action using only the keyboard
- **THEN** focus remains visible and follows a logical order with no keyboard trap

#### Scenario: Validate responsive states
- **WHEN** Playwright renders the available and unavailable catalog states at 390 pixels and 1440 pixels
- **THEN** primary content and actions remain visible without unintended horizontal scrolling and axe reports no serious or critical finding

### Requirement: Bounded Bootstrap Frontend Payload
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip and the lazy catalog route at or below 150 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial and catalog-route JavaScript remain within their gzip budgets

#### Scenario: Inspect browser storage
- **WHEN** the bootstrap browser smoke test completes
- **THEN** browser storage and the current URL contain no identity secret or token material
