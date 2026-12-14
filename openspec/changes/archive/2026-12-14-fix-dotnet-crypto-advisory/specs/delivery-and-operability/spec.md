## ADDED Requirements

### Requirement: NuGet Dependency Security Fixes
Every NuGet package version that a .NET project or test project names SHALL be set centrally in `src/backend/Directory.Packages.props`, with transitive pinning on, and no project file SHALL set its own `Version` or `VersionOverride`; the local tool manifest `.config/dotnet-tools.json` is outside this requirement. NuGet's vulnerability audit SHALL stay on for direct and transitive packages and SHALL fail the restore on a reported advisory. No MSBuild file, NuGet configuration, script, or CI step SHALL turn the audit off, narrow it to direct packages, raise its level, exclude an audit warning from errors, or suppress an advisory, except a `NuGetAuditSuppress` entry for one advisory that an owner-approved OpenSpec change records with the reason no fix route exists and the entry's removal condition. A fix for an advisory against a NuGet package SHALL take the first of these routes that reaches a fixed version: raise a direct package, or an existing central pin of the parent package family, within its current major version, when that release brings the fixed version; or add a central `PackageVersion` pin for the transitive package within its current major version, with a comment naming the advisory and when the entry can be removed. A new major version of a package, or a move that would take EF Core or Npgsql off the line decision record 0004 holds, SHALL come through its own OpenSpec change. The restore audit does not see the .NET shared frameworks: when an advisory names a version of `Microsoft.NETCore.App` or `Microsoft.AspNetCore.App` that the release image or the SDK pinned in `global.json` carries, a fix SHALL move `global.json` and the release image's SDK and runtime stages to the servicing release that fixes it.

#### Scenario: Fix through a direct or parent upgrade
- **WHEN** a release in the current major version of a direct package, or of a centrally pinned parent family, brings an advisory's fixed version
- **THEN** the fix raises that central version and adds no transitive pin

#### Scenario: Fix through a central transitive pin
- **WHEN** no release of the parent package moves a transitive package to a fixed version
- **THEN** the fix adds a central pin for that package within its current major version, with a comment naming the advisory and the removal condition, and the restore reports no advisory

#### Scenario: No route fixes it
- **WHEN** a restore reports an advisory that no route in the package's current major version fixes
- **THEN** an OpenSpec change records the advisory and either takes the major upgrade or, with the owner's approval, adds a `NuGetAuditSuppress` entry for that one advisory with its removal condition; nothing else silences the audit

#### Scenario: An advisory names a shared framework
- **WHEN** an advisory names the `Microsoft.NETCore.App` or `Microsoft.AspNetCore.App` version that the release image or the pinned SDK carries
- **THEN** the fix moves `global.json`, the image's SDK stage, and its runtime stage to the fixed servicing release, and the image build and stack gates pass on it
