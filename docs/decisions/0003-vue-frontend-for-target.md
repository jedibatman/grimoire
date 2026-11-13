# 0003. Vue 3 Frontend for the Target

- Status: Accepted
- Current state: Not current
- Date: 2026-07-21
- Related: [Vue 3 Strict-TypeScript Application](../../openspec/specs/vue-frontend-application/spec.md#requirement-vue-3-strict-typescript-application), [bootstrap-dotnet-platform archive](../../openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/design.md)

## Context

Grimoire's browser UI is Phoenix LiveView. The planned .NET target needs its own browser frontend, which means translating about 13,375 lines of LiveView (the count when the choice was made) into a separate application while ASP.NET Core and typed APIs own the hard state. The project has one maintainer, so translation and maintenance weight matter more than ecosystem size.

## Decision

The target frontend is Vue 3 with Vite.

Three independent research spikes scored React, Vue, and Angular against identical criteria, using the repository and primary sources:

| Candidate | Advocate score | Conclusion |
| --- | ---: | --- |
| React 19.2 with Router, Vite, Query, React Hook Form, Zod, and React Aria | 43/50 | Strongest ecosystem and primitives; flexible but convention-dependent; a close second that needs more state and tooling decisions from one maintainer |
| Vue 3 with Vite, Router, Query, limited Pinia, vee-validate, Zod, and Reka | 42/50 | A component model close to LiveView's HEEx templates; explicit single-file components, though their discipline must be configured; the best balance for the LiveView code and server-owned state |
| Angular 22 with standalone components, signals, and CDK | 42/50 | The strongest integrated structure, but more framework weight and release cadence than the project needs |

Three neutral voters, covering the current product, delivery, and .NET architecture, each ranked Vue first, React second, and Angular third: a 3-0 decision for Vue. Their shared reasoning was that Vue keeps translation and maintenance weight lowest while the backend owns the hard state. React stays the fallback if staffing or ecosystem needs change, and Angular would suit a much larger frontend team.

The Repository Owner accepted Vue on 2026-07-21 and waived a separate throwaway code spike, because the project is local-only and that effort was better spent on replacement code. The first target slice carried the validation instead. It had to prove:

- strict TypeScript and generated OpenAPI types;
- same-origin routing from one image, direct refresh, and API routes ahead of the SPA fallback;
- a read-only catalog browse, search, and detail path against real local data;
- browser tests at 390 px and 1440 px with keyboard focus and automated accessibility checks;
- initial JavaScript at or below 250 KiB gzip, and the catalog route at or below 150 KiB gzip;
- no unexpected correctness errors and no token in browser storage.

The keep verdict on 2026-11-13 confirmed Vue: the bootstrap passed every criterion. Its archived design holds the evidence, including 43,272 B gzip of initial JavaScript and 11,737 B for the catalog route.

## Consequences

- The target frontend uses Vue single-file components with the Composition API, Vite, Vue Router, and TanStack Query, as the [Vue application requirement](../../openspec/specs/vue-frontend-application/spec.md#requirement-vue-3-strict-typescript-application) defines. Browser types are generated from the target OpenAPI document and used only through a small app-owned adapter, as the [generated browser API boundary requirement](../../openspec/specs/vue-frontend-application/spec.md#requirement-generated-browser-api-boundary) defines.
- The bootstrap also chose app-owned CSS tokens for styling.
- Pinia, form libraries, Tailwind, and headless component libraries are added only when an implemented workflow shows a need.
- Server and domain validation stay authoritative. The frontend never owns the hard state.

## Becomes Current When

The `cut-over-and-retire-phoenix` change makes the .NET and Vue target the canonical local runtime and retires Phoenix. Until then, Phoenix LiveView is the current browser UI, and Vue runs only in the noncanonical target.
