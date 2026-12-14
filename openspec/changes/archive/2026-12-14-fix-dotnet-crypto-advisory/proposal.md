## Why

On 2026-12-10 GitHub published GHSA-jhxf-6qff-p2jg (CVE-2026-128145, high, a .NET denial of service). It covers `Microsoft.Bcl.Cryptography` 10.0.0 to 10.0.15 and 11.0.0, `System.Text.Json` and `System.Formats.Cbor` in the same ranges, and the .NET shared runtime 10.0.0 to 10.0.15 and 11.0.0. The fixed releases are 10.0.16 and 11.0.1, both published 2026-12-08.

Since then every restore of `src/backend/Grimoire.slnx` stops on NuGet audit error NU1903 for `Microsoft.Bcl.Cryptography` 10.0.2, so `pnpm validate` fails on `main` at its first .NET step (`dotnet format`, which restores first), CI's .NET jobs fail at their `dotnet restore` step, and the `Dockerfile`'s restore fails too, so no image builds for `pnpm start` either. Nothing in the repository changed; the advisory did. The package comes in transitively: the IdentityModel family at 8.23.0, which the OpenID Connect handler and OpenIddict reach, declares `Microsoft.Bcl.Cryptography` 10.0.2 or later. The release image also runs the affected runtime: `mcr.microsoft.com/dotnet/aspnet:11.0.0-alpine3.24`. Further advisories published the same day name only the ASP.NET Core shared framework 11.0.0 (for example GHSA-47mj-p88x-hjwc), also fixed in 11.0.1; the restore audit never sees those, because the app is framework-dependent.

**Status: plan review closed after two rounds, implementation review closed after one, 2026-12-14.**

## What Changes

- **A central transitive pin** in `src/backend/Directory.Packages.props`: `Microsoft.Bcl.Cryptography` 10.0.16, with a comment naming the advisory and when the entry can be removed. No IdentityModel release moves the dependency (8.25.0, the newest, still declares 10.0.2), so no direct upgrade reaches the fix (design Decisions 1 and 2).
- **The patched .NET 11 servicing release** for the SDK and the release image: `global.json` 11.0.100 → 11.0.101, the `Dockerfile` publish stage `sdk:11.0.100-alpine3.24` → `sdk:11.0.101-alpine3.24`, and the runtime stage `aspnet:11.0.0-alpine3.24` → `aspnet:11.0.1-alpine3.24`. The development guide's SDK note follows (design Decision 3).
- **A requirement** that records how a NuGet security fix chooses its route, that nothing silences the audit except an owner-approved, single-advisory suppression when no fix route exists, and that a shared-framework advisory moves the SDK and image: the .NET sibling of "npm Dependency Security Fixes".
- **The documented post-bump check:** the glossary performance client's `--only first-list` run, which `docs/operations/operations.md` asks for after any `aspnet` image or SDK bump (design Decision 5).

No route, contract, schema, or application code changes. EF Core and Npgsql stay on 10.x (decision record 0004). The `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` 11.0.0 packages keep their versions: no advisory names them.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: gains "NuGet Dependency Security Fixes" (the audit stays on, silenced only by an owner-approved single-advisory suppression when no route fixes it; a direct or parent-family raise first, then a commented central transitive pin within the package's current major version; an advisory against either shared framework moves the SDK and release image to the fixed servicing release).

## Impact

- **Files:** `src/backend/Directory.Packages.props`, `global.json`, `Dockerfile`, and `docs/development/development.md` (shared with `add-ios-app-foundation`, which lists it as shared, not owned).
- **Exposure:** the release image moves from runtime 11.0.0 to 11.0.1, the servicing release that fixes this advisory and 23 others. Developers and CI need SDK 11.0.101 or a later 11.0.1xx patch; `rollForward: latestPatch` still allows later patches. CI's `setup-dotnet` reads `global.json`, so no workflow file changes.
- **Coordination:** no path overlaps a `building` change's owned paths. `.github/workflows/ci.yml` (owned by `track-and-shorten-validation`) is not touched.
- **After the merge:** CI's .NET jobs can only confirm the fix once the owner approves uploading `main`; that is noted in the evidence, not a task of this change. `track-and-shorten-validation` waits on green CI and so on this change.
- **Not in scope:** raising the other 11.0.0 Microsoft packages to 11.0.1, raising the IdentityModel family, and any NuGet audit gate beyond the existing `TreatWarningsAsErrors` restore.
