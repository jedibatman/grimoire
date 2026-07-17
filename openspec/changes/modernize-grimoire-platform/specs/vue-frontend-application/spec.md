## ADDED Requirements

### Requirement: Vue is the selected client platform
The browser application SHALL use Vue 3 Single-File Components, Composition API, strict TypeScript, Vue Router, and Vite, with no Nuxt or production Node server in the initial target.

#### Scenario: The production application is packaged
- **WHEN** the frontend build completes
- **THEN** its static output is served from the same ASP.NET Core image and origin as the BFF and public API

### Requirement: Client state has one explicit owner
URL state SHALL own navigation and shareable filters, TanStack Query SHALL own remote/server state, form scope SHALL own unsaved inputs, Pinia SHALL be limited to proven cross-route client-only state, and the backend SHALL own authorization and domain truth.

#### Scenario: A catalog filter changes
- **WHEN** a user changes search, set, rarity, color, type, sort, or acquisition context that must survive navigation
- **THEN** the URL becomes authoritative and back, forward, refresh, and deep links reproduce the view without duplicating that state into Pinia

#### Scenario: A playtest action is submitted
- **WHEN** the user selects a legal action, input, or target
- **THEN** Vue sends the opaque session, action identity, state version/hash, and idempotency key while the backend validates and returns only the next viewer-scoped projection

### Requirement: Browser contracts are generated and insulated
The frontend SHALL generate strict TypeScript types from the browser OpenAPI document and SHALL access them through feature-local API/query adapters rather than coupling presentation components directly to generated transport types.

#### Scenario: A browser contract changes
- **WHEN** OpenAPI generation changes a request or response type
- **THEN** CI detects generated-client drift and affected feature adapters or tests must be updated before merge

### Requirement: Browser authentication uses the BFF boundary
The Vue application SHALL use secure same-origin HttpOnly cookies and antiforgery protection, SHALL NOT store OAuth access or refresh tokens in browser storage, and SHALL treat route guards as navigation behavior rather than authorization.

#### Scenario: An unsafe cookie-authenticated command is sent
- **WHEN** Vue creates, updates, deletes, links, imports, retries, cancels, or starts an authenticated operation
- **THEN** it sends a valid antiforgery value and the backend independently enforces identity, entitlement, scope, admin, and ownership rules

### Requirement: Existing interaction behavior remains accessible and responsive
The replacement SHALL preserve the intent of catalog, collection, deck, analytics, admin, settings, and playtester workflows at mobile and desktop sizes while meeting WCAG 2.2 AA targets for semantics, keyboard operation, focus, contrast, announcements, and error association.

#### Scenario: A modal, filter overlay, or context menu closes
- **WHEN** a keyboard user presses Escape or completes the interaction
- **THEN** the overlay closes and focus returns predictably to its trigger

#### Scenario: Infinite catalog results are available
- **WHEN** more results can be loaded
- **THEN** automatic loading is supplemented by an operable fallback and loading/result changes are announced without trapping keyboard users

### Requirement: UI primitives and features remain app-owned
Vue features SHALL be organized by product capability, SHALL wrap third-party accessibility primitives behind Grimoire-owned components, and SHALL preserve current visual tokens during behavioral migration rather than combining replatforming with a broad redesign.

#### Scenario: A component becomes feature-spanning or state-heavy
- **WHEN** a route component accumulates unrelated querying, form, presentation, and orchestration responsibilities
- **THEN** it is split into focused feature components and composables with documented ownership before the slice exits review

### Requirement: The code spike gates broad Vue migration
A bounded production-shape spike SHALL prove catalog browse/detail, mobile collection add, session/antiforgery, OpenAPI generation, accessibility, responsive behavior, direct routing, build output, and state ownership before additional product routes migrate.

#### Scenario: The spike fails a mandatory gate
- **WHEN** parity, accessibility, type safety, contract generation, security, deployment, or maintainability exit criteria fail
- **THEN** broad Vue implementation pauses for correction or an explicit OpenSpec decision to revisit the framework vote

