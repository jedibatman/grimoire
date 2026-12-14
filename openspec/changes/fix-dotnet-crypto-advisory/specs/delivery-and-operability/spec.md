## ADDED Requirements

### Requirement: NuGet Dependency Security Fixes
Every NuGet package version for the .NET solution SHALL be set centrally in `src/backend/Directory.Packages.props`, with transitive pinning on. NuGet's vulnerability audit SHALL stay on and SHALL fail the restore on a reported advisory; no project or props file SHALL suppress an advisory, exclude an audit warning from errors, or lower the audit level. A fix for an advisory against a NuGet package SHALL take the first of these routes that reaches a fixed version: raise a direct package within its current major version, when that release brings the fixed version; or add a central `PackageVersion` pin for the transitive package within its current major version, with a comment naming the advisory and when the entry can be removed. A new major version of a package, or a move that would take EF Core or Npgsql off the line decision record 0004 holds, SHALL come through its own OpenSpec change. When an advisory also covers the .NET shared runtime, the same fix SHALL move the SDK pinned in `global.json` and the release image's SDK and runtime stages to the servicing release that fixes it.

#### Scenario: Fix through a direct upgrade
- **WHEN** a release in the current major version of a direct package brings an advisory's fixed version
- **THEN** the fix raises that package's central version and adds no transitive pin

#### Scenario: Fix through a central transitive pin
- **WHEN** no release of the parent package moves a transitive package to a fixed version
- **THEN** the fix adds a central pin for that package within its current major version, with a comment naming the advisory and the removal condition, and the restore reports no advisory

#### Scenario: The audit stays on
- **WHEN** a restore reports an advisory that no route in the package's current major version fixes
- **THEN** the restore keeps failing, and the advisory is recorded in an OpenSpec change instead of suppressed

#### Scenario: An advisory covers the shared runtime
- **WHEN** an advisory names the .NET shared runtime version the release image uses
- **THEN** the fix moves `global.json`, the image's SDK stage, and its runtime stage to the fixed servicing release, and the image build and stack gates pass on it
