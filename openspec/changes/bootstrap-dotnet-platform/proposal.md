## Why

The rewrite needs a runnable target foundation now that Phoenix is frozen as local reference code. A small end-to-end .NET 11 and Vue 3 slice will validate the chosen architecture, a read-only connection to existing PostgreSQL data, and the local developer workflow before broader feature migration begins.

## What Changes

- Add the initial .NET 11 modular-monolith solution and Vue 3/Vite/strict-TypeScript application, with explicit backend, domain, infrastructure, frontend, and test boundaries.
- Serve the production Vue build from ASP.NET Core as one same-origin application while retaining a fast Vite development loop.
- Adopt the existing PostgreSQL 16 schema read-only, fingerprint the expected legacy schema, and establish EF Core ownership only for target-owned platform tables and migrations.
- Add a representative read-only catalog path from Vue through ASP.NET Core to the existing database so the stack choice is validated against real Grimoire data rather than a toy endpoint.
- Add generated OpenAPI client use, health/readiness endpoints, structured local diagnostics, and automated unit, integration, architecture, frontend, accessibility, and browser smoke checks.
- Add a target-specific local Compose path that works with both a clean database and the preserved existing local database without requiring Phoenix to proxy or host the target.
- Keep identity migration, public API parity, product writes, background jobs, and Phoenix retirement outside this change; the representative browser path uses an explicit development-only local identity boundary and grants no production compatibility claim.

## Capabilities

### New Capabilities

- `modern-dotnet-platform`: The .NET 11 modular-monolith boundaries, legacy-data inspection rules, API conventions, target migration ownership, and representative vertical-slice foundation.
- `vue-frontend-application`: The Vue 3 application shell, generated API-client boundary, same-origin release shape, accessibility baseline, and frontend validation contract.
- `delivery-and-operability`: The repeatable local Compose workflow, target image, health/readiness behavior, diagnostics, test gates, and recovery/reset expectations for the replacement stack.

### Modified Capabilities

<!-- No existing capability requirements change. The catalog path is a read-only
     implementation probe against the normative catalog behavior, not a catalog
     cutover or a new public contract. -->

## Impact

- Adds the first target-stack source, tests, generated-contract workflow, and build configuration alongside the frozen Phoenix reference implementation.
- Updates repository working rules so the approved target paths and independent local topology are authoritative before implementation begins.
- Adds .NET 11, ASP.NET Core, EF Core 10 with Npgsql (until a stable Npgsql EF Core 11 provider ships), Vue 3, Vite, TypeScript, and the selected frontend testing/linting dependencies.
- Adds a target-specific local Compose entry point and image while preserving the current PostgreSQL volume and stable identifiers.
- Reads existing catalog tables but does not write product data, replace identity, accept legacy tokens, or route existing Phoenix traffic.
- Establishes the implementation substrate for later bounded catalog, identity, collection, analytics, deck, rules, playtesting, and retirement changes.
