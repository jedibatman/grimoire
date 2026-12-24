## MODIFIED Requirements

### Requirement: npm Dependency Security Fixes
Every npm dependency in the repository's `package.json` files SHALL be pinned to an exact version and resolved through the committed `pnpm-lock.yaml`. A fix for a security advisory against an npm package SHALL take the first of these routes that reaches a fixed version: upgrade a direct dependency within its current major version; refresh a transitive dependency within the ranges its parents declare; or add an `overrides` entry to `pnpm-workspace.yaml` that is scoped to the parent holding the vulnerable version, stays within the overridden package's current major version, and carries a comment naming the advisories and when the entry can be removed. A transitive package MAY move to a new major version when one of the first two routes brings it. A new major version of a direct dependency, or an override outside the overridden package's current major version, SHALL come through its own OpenSpec change. An override MAY instead remove a transitive package, scoped to the parent that declares it, when none of the three routes above reaches a fixed version and that parent never loads the package; a removal SHALL come through its own OpenSpec change, SHALL carry a comment naming the advisories and when the entry can be removed, and SHALL be recorded with evidence that the parent's published files do not load the package and that the parent works without it. No such fix SHALL change the pinned pnpm or OpenSpec CLI versions.

#### Scenario: Fix through a direct upgrade
- **WHEN** an advisory's fixed version is reached by a release in the current major version of a direct dependency, directly or through what that release pulls in
- **THEN** the fix raises that dependency's exact pin and the lockfile, and adds no override

#### Scenario: Fix through a lockfile refresh
- **WHEN** a fixed version of a transitive package lies within the ranges its parents already declare
- **THEN** the fix re-resolves that package in the lockfile, changes no `package.json`, and adds no override

#### Scenario: A pinned parent blocks the fix
- **WHEN** a parent pins a transitive package to a vulnerable version exactly, and no release in the parent's current major version moves it
- **THEN** the fix adds an override scoped to that parent, within the transitive package's current major version, with a comment naming the advisories and the removal condition, and the frozen install resolves the fixed version

#### Scenario: Only a new major version fixes it
- **WHEN** reaching a fixed version needs a new major version of a direct dependency, or an override across the transitive package's major version
- **THEN** the advisory stays open and is recorded in the change that found it, until an OpenSpec change takes that major upgrade or removes the package

#### Scenario: A parent never loads the vulnerable package
- **WHEN** no upgrade, refresh, or override within the current major version reaches a fixed version, and the parent declares the package, or the package that brings it, but never loads it
- **THEN** an OpenSpec change MAY remove it with an override scoped to that parent, and the frozen install holds no copy under that parent, the tests that load the parent pass, and the design records the evidence

#### Scenario: Governance pins hold
- **WHEN** a security fix changes the lockfile
- **THEN** a frozen install still resolves pnpm 10.17.1 and OpenSpec 1.4.1, and governance validation passes
