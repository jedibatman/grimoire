# 0004. .NET 11 Feature-First Modular Monolith

- Status: Accepted
- Current state: Not current
- Date: 2026-07-20
- Related: [Feature-First .NET Modular Monolith](../../openspec/specs/modern-dotnet-platform/spec.md#requirement-feature-first-net-modular-monolith), [bootstrap-dotnet-platform toolchain amendment](../../openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/design.md#toolchain-amendment-2026-11-13)

## Context

Grimoire is moving from Phoenix to a .NET backend. One person maintains it, and it runs only locally. The backend shape therefore has to keep each feature easy to find and change, keep features from tangling, and avoid ceremony the project does not need, such as layered abstractions or independently deployed services.

## Decision

The target backend is one ASP.NET Core application organized by feature: a modular monolith.

- **Stack.** .NET 11, ASP.NET Core 11, EF Core with Npgsql, and PostgreSQL 16.
- **Features first.** Each feature keeps its endpoints, services, validators, EF configurations, and tests together. Grimoire prefers this over textbook four-layer Clean Architecture, a mediator by default, generic repositories, object mappers, or a project per feature.
- **Boundaries.** Architecture tests stop a feature from using another feature's internal endpoints, handlers, or persistence. Cross-feature behavior goes through explicit contracts or read projections. Infrastructure holds adapters, not product rules. A pure game-rules library may take only approved pure or base-class-library dependencies.
- **One build.** There is one backend build and image. Local Compose may run web, worker, and one-shot migration roles from that image, and only the migration role receives the credential that can change the schema. That is room to grow, not a claim that separate roles are deployed anywhere.

On 2026-11-13 the Repository Owner moved the target from .NET 10 LTS to .NET 11. .NET 11 is a standard-term release supported through 2028-11-14, the same end date as .NET 10 LTS under the [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy), so the move cost no support window.

One exception applies: EF Core and Npgsql stay on the supported 10.x line until a stable Npgsql EF Core 11 provider ships. At the time of the move, the only Npgsql EF Core 11 build was a release candidate that required an exact EF Core release candidate, and prerelease packages are not used in the persistence layer. EF Core 10 is supported through the same 2028-11-14 date.

## Consequences

- The [modular monolith requirement](../../openspec/specs/modern-dotnet-platform/spec.md#requirement-feature-first-net-modular-monolith) binds the target: a pinned .NET 11 SDK, the `net11.0` framework, one composition root organized by feature, and architecture tests that enforce the boundaries.
- Moving EF Core, its tool, and Npgsql to 11.x is a separate bounded change, opened when a stable Npgsql EF Core 11 provider ships. It changes package and tool pins and this exception, not the decision.
- Moving to the next LTS line later requires its own change.

## Becomes Current When

The `cut-over-and-retire-phoenix` change makes the .NET and Vue target the canonical local runtime and retires Phoenix. Until then, Phoenix is the canonical runtime and data writer, and the .NET backend runs only as the noncanonical target.
