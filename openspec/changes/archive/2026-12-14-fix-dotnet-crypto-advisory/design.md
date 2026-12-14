## Context

`dotnet restore src/backend/Grimoire.slnx` on `main` at `6a9b9be4`, 2026-12-14, fails in `Grimoire.Server`, `Grimoire.Server.Tests`, `Grimoire.Server.IntegrationTests`, and `Grimoire.Server.OperationsSpikeHost` with:

```
error NU1903: Warning As Error: Package 'Microsoft.Bcl.Cryptography' 10.0.2 has a known high severity vulnerability, https://github.com/advisories/GHSA-jhxf-6qff-p2jg
```

`src/backend/Directory.Build.props` sets `TreatWarningsAsErrors`, so the audit warning stops the restore. `Grimoire.GameRules` and its tests do not reach the package. The same restore runs first in `pnpm validate`'s `dotnet format` step, in CI's `Restore solution` step (`dotnet format` there runs with `--no-restore`), and in the `Dockerfile`'s publish stage, so all three fail. No file in the repository sets `NuGetAudit`, `NuGetAuditMode`, `NuGetAuditLevel`, `NuGetAuditSuppress`, `NoWarn`, or `WarningsNotAsErrors` for audit codes, and there is no `nuget.config` or `Directory.Build.targets`; the SDK's defaults (audit on, all packages, level low) apply.

`dotnet nuget why src/backend/Grimoire.slnx Microsoft.Bcl.Cryptography` shows one source: `Microsoft.IdentityModel.Tokens` 8.23.0, reached through `Microsoft.AspNetCore.Authentication.OpenIdConnect` 11.0.0 → `Microsoft.IdentityModel.Protocols.OpenIdConnect`, and through OpenIddict 7.8.0's server, validation, and abstractions packages. `src/backend/Directory.Packages.props` already pins the IdentityModel family at 8.23.0 with `CentralPackageTransitivePinningEnabled`.

The advisory (`gh api /advisories/GHSA-jhxf-6qff-p2jg`): high severity, published 2026-12-10. Affected and fixed:

| Package | Affected | Fixed |
| --- | --- | --- |
| `Microsoft.Bcl.Cryptography`, `System.Text.Json`, `System.Formats.Cbor` | 10.0.0 to 10.0.15; 11.0.0 | 10.0.16; 11.0.1 |
| `Microsoft.NETCore.App.Runtime.*` (the shared runtime) | 10.0.0 to 10.0.15; 11.0.0 | 10.0.16; 11.0.1 |

Other advisories published 2026-12-10 name only `Microsoft.AspNetCore.App.Runtime.*` 11.0.0, fixed in 11.0.1 (for example GHSA-47mj-p88x-hjwc, medium, and GHSA-c5hg-8685-jpp7, low). The app is framework-dependent, so its restore never audits runtime packs and never reports these.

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

The `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` packages pinned at 11.0.0 keep their versions because no advisory names them (the GitHub advisory API lists none for `Microsoft.AspNetCore.Authentication.OpenIdConnect`, `Microsoft.AspNetCore.OpenApi`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Extensions.ApiDescription.Server`, or `Microsoft.Extensions.TimeProvider.Testing` at 11.0.0). The OpenID Connect handler and OpenAPI packages ship their own `lib/net11.0` assemblies, which publish with the app, so a later advisory against them would need their own raise; this change does not take one.

The move also takes in the ASP.NET Core shared-framework advisories in Context, which the image's `aspnet:11.0.1` fixes.

### 4. Record the route as a requirement

"NuGet Dependency Security Fixes" in `delivery-and-operability` mirrors "npm Dependency Security Fixes":

- The audit stays on, for all packages, and fails the restore. Nothing in an MSBuild file, NuGet configuration, script, or CI step silences it. The one exception is a `NuGetAuditSuppress` entry for a single advisory, added only by an owner-approved OpenSpec change that records why no fix route exists and when the entry goes. Without that door, an advisory with no in-major fix would stop every restore on `main` until a major upgrade lands; the npm rule lets such an advisory stay open in the same way.
- A fix first raises a direct package, or an existing central pin of the parent family (as the IdentityModel family is here), when a release in its current major version brings the fixed version. Otherwise it adds a commented central pin within the transitive package's current major version.
- A new major version, or a move off decision record 0004's EF Core and Npgsql line, comes through its own change.
- The restore audit does not see the shared frameworks. An advisory naming the `Microsoft.NETCore.App` or `Microsoft.AspNetCore.App` version that the image or pinned SDK carries moves `global.json` and both image stages to the fixed servicing release. Nothing detects those automatically today; adding a detector is not in scope.
- `.config/dotnet-tools.json` (`dotnet-ef`) is outside central package management and the audit, so the requirement excludes it.

### 5. Run the documented post-bump check

`docs/operations/operations.md` (Rules Support Snapshot, Build time) asks for the glossary performance client with `--only first-list` after any bump of the `aspnet` runtime image or the .NET SDK, and expects each restart round's `1510` in `snapshotBuilds` to be about 4 seconds. That run needs the owner's Comprehensive Rules edition ingested into the `grimoire-validate` stack (`scripts/perf/README.md`, Mechanic Glossary). The owner's edition is in the main checkout's ignored `.tmp/catalog-imports/`; the build copies it (never links or stages it) into the build worktree's `.tmp/catalog-imports/`, ingests it with `pnpm rules:ingest --profile validate`, and runs the client there after `pnpm validate`. A round well above 4 seconds stops the change for the owner.

## Risks / Trade-offs

- **CI confirms only after the upload.** The local gate runs the same restore, format, build, and tests; CI's own run waits for the owner to approve uploading `main`.
- **SDK 11.0.101 is required locally.** The owner's machine has 11.0.101. A machine with only 11.0.100 now fails `global.json` resolution and must install the patch.
- **The image build pulls two new base images.** `pnpm validate`'s image build and clean-volume stack gates exercise them.
- **Runtime 11.0.1 carries other servicing fixes.** The full gate is the proof: unit, integration, browser, and stack-restart lanes all run on it.
- **Known load-sensitive flakes** (for example `JobLifecyclePostgreSqlTests.Case15StuckSignalRowIsRescuedSoTheNextDailySignalRuns`) may stop a run; evidence records a rerun if one recurs.

## Evidence

Build on `change/fix-dotnet-crypto-advisory/1`, cut from `main` at `fcd86b57`, 2026-12-14 (tasks 2.1 to 2.3):

- `dotnet --version` in the repository prints 11.0.101.
- `dotnet restore src/backend/Grimoire.slnx` restores all six projects with no NU19xx warning or error.
- `dotnet nuget why src/backend/Grimoire.slnx Microsoft.Bcl.Cryptography` names only `Microsoft.Bcl.Cryptography@10.0.16`, on all 70 paths.
- `dotnet list src/backend/Grimoire.slnx package --vulnerable --include-transitive` reports no vulnerable package in any of the six projects.
- `git grep -n -i -E "NuGetAudit|NU190[1-4]|NoWarn|WarningsNotAsErrors"` outside `openspec/` finds only the property lists in `tests/Grimoire.GameRules.Tests/Architecture/LibraryProjectTests.cs` and three test method names containing `NoWarning`: no audit setting anywhere. The reviewed plan said two such names; the third, `ARowWithAMappingErrorCarriesNoWarnings`, was missed, and task 2.3 now says three.

Gate on the working tree committed as `7f80c133`, 2026-12-14 (task 3.1):

- `pnpm validate` passed end to end in one run, 8m24s wall time, starting at a 1-minute load of 4.45 (15-minute load 22.80, from other work on the machine). Every prefix step passed, `dotnet format --verify-no-changes` (whose restore failed on `main`) included. `Grimoire.GameRules.Tests` 1,710 passed, `Grimoire.Server.IntegrationTests` 5,173 passed, `Grimoire.Server.Tests` 445 passed, with 0 failed and only the explicit tests not run. The frontend check and e2e lane, script tests, the four EF model checks, the image build on the new base images, and the clean-volume stack start, verify, and restart gates passed. The run's summary flagged the frontend and stack lanes as slower than their baselines (+33% and +27%), consistent with the load.
- `docker run --rm --entrypoint dotnet grimoire-validate:local --list-runtimes` lists `Microsoft.AspNetCore.App 11.0.1` and `Microsoft.NETCore.App 11.0.1`.
- `pnpm check:naming`: no hits. `pnpm check:write-set`: 6 committed changed paths, all inside the declared set.

Glossary performance check, 2026-12-14 (task 3.2), on a clean `grimoire-validate` stack with the committed seed bootstrapped, the owner's 2026-11-06 edition ingested (3,339 rules, 157 headings), and `db` and `web` limited to 2 CPUs and 2 GiB: `node scripts/perf/glossary/perf.mjs --only first-list` passed. The three restart rounds' `1510` snapshot builds took 4,180, 4,120, and 4,146 ms for 33,383 cards, about 4 seconds as the operations guide expects. A fourth entry, 39,454 ms, is the build started by the manual `web` restart before the client ran, while `uptime` showed a 1-minute load between 7 and 11 (the client records only its own starting load), which the guide says does not count. First reads took 3,726, 3,644, and 3,607 ms against the 5,000 ms budget, in line with the README's 3,536 to 3,632 ms. The stack was stopped afterwards.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 (plan) | Independent general-purpose reviewer, 2026-12-14 | (1) The operations guide's post-bump glossary perf check was missing. (2) The requirement's first route named only direct packages, not a centrally pinned parent family like IdentityModel. (3) The runtime clause and its scenario disagreed, and named only the .NET runtime, not the ASP.NET Core shared framework. Minor: wrong reason for keeping the 11.0.0 packages; CI fails at restore, and the image build fails too; the suppression ban had gaps (audit mode, NuGet config, scripts, CI); task 2.2 had no check; a no-fix advisory would block `main` forever; no post-upload CI confirmation; the tool manifest's status | Task 3.2 and Decision 5 add the perf check; the requirement names parent-family pins, both shared frameworks, and the audit's blind spot, with matching scenarios; the ban covers every place and allows only an owner-approved single-advisory suppression; Context, Decision 3, and task 2.2's checks corrected; post-upload CI recorded as outside the tasks; the tool manifest excluded |
| 2 (plan) | Same reviewer, 2026-12-14 | None. Minor: task 3.2's commands lacked `--out`, the ingest flags, and the perf prerequisites (reset, bootstrap, 2-CPU limits); the requirement's first sentence read as requiring a central pin for every transitive package; task 2.3's grep also matches two test names, and task 2.2's image check needs task 3.1's build | Task 3.2 spells out the README steps and flags; the requirement now says no project sets its own version; task 2.3's expectation corrected and the image check moved to task 3.1. Plan review closed: no further material findings |
| 1 (implementation) | Independent general-purpose reviewer, 2026-12-14 | None. It re-ran the restore, `nuget why`, the vulnerable-package list, the audit grep, the image runtime list, and the governance checks, and matched the Evidence against the validate log and `perf.json`. Minor: task 2.3's count changed from two to three test names without a note; "gate on the build commit" was loose, as the gate ran on the tree then committed; the excluded build's load could not be checked against `perf.json` | Evidence notes the count correction, names the gate's tree, and states the load as `uptime` showed it. No further material findings |
