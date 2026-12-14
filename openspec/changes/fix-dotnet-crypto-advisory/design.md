## Context

`dotnet restore src/backend/Grimoire.slnx` on `main` at `6a9b9be4`, 2026-12-14, fails in `Grimoire.Server`, `Grimoire.Server.Tests`, `Grimoire.Server.IntegrationTests`, and `Grimoire.Server.OperationsSpikeHost` with:

```
error NU1903: Warning As Error: Package 'Microsoft.Bcl.Cryptography' 10.0.2 has a known high severity vulnerability, https://github.com/advisories/GHSA-jhxf-6qff-p2jg
```

`src/backend/Directory.Build.props` sets `TreatWarningsAsErrors`, so the audit warning stops the restore. `Grimoire.GameRules` and its tests do not reach the package.

`dotnet nuget why src/backend/Grimoire.slnx Microsoft.Bcl.Cryptography` shows one source: `Microsoft.IdentityModel.Tokens` 8.23.0, reached through `Microsoft.AspNetCore.Authentication.OpenIdConnect` 11.0.0 → `Microsoft.IdentityModel.Protocols.OpenIdConnect`, and through OpenIddict 7.8.0's server, validation, and abstractions packages. `src/backend/Directory.Packages.props` already pins the IdentityModel family at 8.23.0 with `CentralPackageTransitivePinningEnabled`.

The advisory (`gh api /advisories/GHSA-jhxf-6qff-p2jg`): high severity, published 2026-12-10. Affected and fixed:

| Package | Affected | Fixed |
| --- | --- | --- |
| `Microsoft.Bcl.Cryptography`, `System.Text.Json`, `System.Formats.Cbor` | 10.0.0 to 10.0.15; 11.0.0 | 10.0.16; 11.0.1 |
| `Microsoft.NETCore.App.Runtime.*` (the shared runtime) | 10.0.0 to 10.0.15; 11.0.0 | 10.0.16; 11.0.1 |

The .NET release metadata lists CVE-2026-128145 among the 24 CVEs fixed by the 11.0.1 servicing release (SDK 11.0.101), 2026-12-08.

`Microsoft.Bcl.Cryptography` 10.0.16's `lib/net10.0` assembly is an 18 KB facade; the cryptography it exposes is in the shared runtime on .NET 10 and later. So on `net11.0` the pin clears the audit, and the code the advisory is about runs from the runtime the host provides: the release image's `aspnet:11.0.0-alpine3.24` today.

## Goals / Non-Goals

**Goals:** a clean restore with the audit still on; the release image on the patched runtime; a rule for the next NuGet advisory.

**Non-Goals:** upgrading packages no advisory names; a separate audit job; changing EF Core or Npgsql (decision record 0004).

## Decisions

### 1. No direct upgrade reaches the fix

The IdentityModel family is the parent. Its newest release, 8.25.0, still declares `Microsoft.Bcl.Cryptography` 10.0.2 for every target, so raising the family changes nothing the advisory cares about. `Microsoft.AspNetCore.Authentication.OpenIdConnect` 11.0.1 exists, but the central pins already decide the IdentityModel version it gets, so raising it does not move the package either. The route that reaches a fixed version is the central transitive pin.

### 2. Pin `Microsoft.Bcl.Cryptography` 10.0.16 centrally

Add `<PackageVersion Include="Microsoft.Bcl.Cryptography" Version="10.0.16" />` to `src/backend/Directory.Packages.props`, after the IdentityModel family, with a comment naming GHSA-jhxf-6qff-p2jg and the removal condition: drop the entry once the pinned IdentityModel family declares 10.0.16 or later. `CentralPackageTransitivePinningEnabled` applies it to every project, test projects included, because they import that file.

10.0.16 rather than 11.0.1: it is the smallest move that fixes, and it stays inside the major version the parent declares. Both were published 2026-12-08; there is no older fixed release to prefer. On `net11.0` either resolves to a facade over the runtime, so the choice does not change runtime behavior.

Not taken: `NuGetAuditSuppress`, `NoWarn` for NU1901 to NU1904, `WarningsNotAsErrors`, or lowering `NuGetAuditLevel`. Each would hide this advisory and the next one.

Trial on this worktree, 2026-12-14: with the pin, `dotnet restore src/backend/Grimoire.slnx` restores all six projects with no NU19xx; `dotnet nuget why` shows only `Microsoft.Bcl.Cryptography@10.0.16`; `dotnet list src/backend/Grimoire.slnx package --vulnerable --include-transitive` reports no vulnerable package in any project.

### 3. Move the SDK and the release image to 11.0.1

The advisory names the shared runtime, and the release image ships it. In the same change:

| File | From | To |
| --- | --- | --- |
| `global.json` `sdk.version` | 11.0.100 | 11.0.101 |
| `Dockerfile` publish stage | `mcr.microsoft.com/dotnet/sdk:11.0.100-alpine3.24` | `mcr.microsoft.com/dotnet/sdk:11.0.101-alpine3.24` |
| `Dockerfile` runtime stage | `mcr.microsoft.com/dotnet/aspnet:11.0.0-alpine3.24` | `mcr.microsoft.com/dotnet/aspnet:11.0.1-alpine3.24` |
| `docs/development/development.md` prerequisites | "11.0.100, latest patch" | "11.0.101, latest patch" |

Both image tags exist (`docker manifest inspect`, 2026-12-14). `rollForward: latestPatch` stays, so a later 11.0.1xx SDK still satisfies `global.json`. CI's four `setup-dotnet` steps read `global-json-file: global.json`, so CI installs the new SDK without a workflow edit, and its tests run on runtime 11.0.1. Raising `global.json` also keeps the image's SDK and the pinned SDK the same, as they are today.

The `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` packages pinned at 11.0.0 keep their versions. No advisory names them, they compile against reference assemblies, and at run time the shared framework the image provides wins.

### 4. Record the route as a requirement

"NuGet Dependency Security Fixes" in `delivery-and-operability` mirrors "npm Dependency Security Fixes": the audit stays on and fails the restore; a fix takes a direct upgrade when one reaches the fixed version, and otherwise a commented central pin within the package's current major version; a new major version, or a move that would break decision record 0004's EF Core and Npgsql line, comes through its own change; and an advisory against the shared runtime moves the SDK pin and both image stages to the fixed servicing release.

## Risks / Trade-offs

- **SDK 11.0.101 is required locally.** The owner's machine has 11.0.101. A machine with only 11.0.100 now fails `global.json` resolution and must install the patch.
- **The image build pulls two new base images.** `pnpm validate`'s image build and clean-volume stack gates exercise them.
- **Runtime 11.0.1 carries other servicing fixes.** The full gate is the proof: unit, integration, browser, and stack-restart lanes all run on it.
- **Known load-sensitive flakes** (for example `JobLifecyclePostgreSqlTests.Case15StuckSignalRowIsRescuedSoTheNextDailySignalRuns`) may stop a run; evidence records a rerun if one recurs.

## Evidence

(Filled in during the build.)

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
