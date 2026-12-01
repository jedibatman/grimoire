## ADDED Requirements

### Requirement: Feature-Owned Frontend Registration
Each frontend feature SHALL declare its routes and its primary-navigation entries in its own `src/features/<name>/index.ts`, through one exported `feature` manifest, and the app layer SHALL collect every manifest by pattern with Vite's `import.meta.glob`, so that adding, removing, or changing a feature's routes or navigation entries edits no file outside that feature. Every route component in a manifest SHALL be an `import()` loader. Navigation entries SHALL carry a label, a named route, a visibility (`always`, `signedIn`, `analytics`, or `administrator`), and a numeric order; the shell SHALL render them by order, then by route name, around the shell-owned API documentation link. The collector SHALL sort manifests by feature directory name, and the frontend unit tests SHALL fail when two features declare the same route name or route path, when a navigation entry names no declared route, when a manifest is missing or malformed, or when a feature directory has no `index.ts`.

Each feature with its own lazy route group SHALL declare its gzip budget group in `src/features/<name>/budget.json`, which the bundle budget check SHALL read by pattern; the default route's feature (`home`), which the check counts with the initial JavaScript, has no group. The budget values themselves remain governed by "Bounded Frontend Payload And Browser Storage".

Feature code SHALL reach the server through app-owned API adapter modules under `src/api/`, imported either as `@/api` or as `@/api/<module>`, and SHALL NOT import `src/api/generated/**` or the transport client module. Every `src/features/*/index.ts`, selected by pattern rather than by a list of named files, SHALL contain only type imports, `import()` loaders, and static value imports from an allowlist, kept in the lint configuration, of modules the application already loads initially; any other static value import or re-export SHALL fail lint, and a frontend test SHALL fail when an allowlisted module is not reachable by static imports from `src/main.ts`. Vue Router SHALL still own navigation and TanStack Query server state.

#### Scenario: Add a feature without touching the app layer
- **WHEN** a change adds `src/features/imports/` with an `index.ts` exporting a `feature` manifest with one route and one navigation entry, and a `budget.json`
- **THEN** the route resolves, the entry appears for its visibility, and the budget check covers its chunks, without any edit to `router.ts`, `AppShell.vue`, `src/api/index.ts`, or the budget script

#### Scenario: Two features claim the same route
- **WHEN** two manifests declare the same route name or the same path
- **THEN** the frontend unit tests fail and name both features

#### Scenario: Keep the navigation order stable
- **WHEN** two navigation entries share an order value
- **THEN** the shell renders them by route name, and the rendered order is the same on every build

#### Scenario: An entrypoint pulls its own feature into the initial bundle
- **WHEN** any `src/features/*/index.ts`, including one added by a new feature, statically imports or re-exports a value from its own feature or from a module outside the allowlist, such as `@/shared/cards`
- **THEN** lint fails with the entrypoint message

#### Scenario: A feature imports the generated schema
- **WHEN** a feature module imports `@/api/generated/schema` or the transport client module
- **THEN** lint fails with the API boundary message
