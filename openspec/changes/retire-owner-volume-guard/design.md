## Context

Before the .NET port, the owner's data lived in a Phoenix-era Compose project named `grimoire`: container `grimoire-db-1`, volume `grimoire_postgres-data`. The port's stack deliberately ran beside it in its own project, `grimoire-app`, and grew a guard so nothing it ran could reach the old one:

- `scripts/stack/stack.mjs` exports `PROTECTED_PROJECT`, `PROTECTED_CONTAINER`, and `PROTECTED_VOLUME`; denies every `grimoire_` volume name in `isDeniedVolumeName`; refuses a bind source naming the volume in `checkComposeConfig`; records the volume's metadata at each `start` (`recordProtectedBaseline`, written to `.tmp/stack/protected-volume-baseline.json`); and ends `verify` with a check that the volume kept its identity and no stack container mounts it.
- `scripts/perf/lib/docker.mjs` refuses the container name, the project label, and a mount of the volume; the three `lib/plan.mjs` project checks add a "protected project" note when the refused project is `grimoire`.
- `scripts/operations-evidence/lib/containers.mjs` denies the container name and the project.
- The main spec `delivery-and-operability` names the project and volume in three requirements, and three guides and two tool READMEs say the volume is untouched.

The owner moved their data into `grimoire-app` on 2026-11-24 and 2026-11-25, and the old container and volume were deleted on 2026-11-25 (recorded in the archived `modernize-grimoire-platform` change). Since then the `verify` check reports "not present on this machine" on every run.

## Goals / Non-Goals

**Goals:**

- Stop stating, in the main spec and current docs, that the deleted volume exists or needs protecting.
- Remove the dead code, so the stack script, tools, and tests describe the guards that matter today.
- Keep every boundary that protects real data: `grimoire-app` and its volumes.

**Non-Goals:**

- Changing the `app` or `validate` profiles, `compose.yml`, the users check before reset, or any app code.
- Editing archived changes, which keep the historical wording.
- Deleting stale `.tmp/stack/protected-volume-baseline.json` files on developer machines. They are git-ignored and nothing reads them after this change.

## Decisions

### 1. Retire the guard entirely, not "if present"

The guard is removed, not reworded as "if present". Rewording would keep a named exception for a resource nothing in the repository creates, and keep a `verify` check that can only ever print "not present". If a volume of that name came back, for example from a restored backup, the positive guards below already refuse to touch it, so a named guard adds nothing:

- `checkComposeConfig` requires the configuration's project name to be the profile's, its volume keys to be exactly the profile's two, each to resolve to the profile's exact name, none to be external, and every service mount to be on `ALLOWED_MOUNTS`.
- `checkVolumeInspect`, which runs before reset deletes a volume, requires the exact profile volume name and the profile's Compose project label.
- The performance tools and the operations evidence accept only containers labeled `grimoire-validate`, and the operations evidence additionally denies `grimoire-app`.

So retirement narrows nothing that still exists. The `validate` profile's denial of every `grimoire-app-` volume stays, because it protects the owner's real data.

### 2. Restate the generic boundaries the old clauses carried

Some spec clauses combined the owner guard with a boundary that still matters. Those keep the boundary in general terms rather than disappearing:

- Reset: "MUST refuse to delete an externally selected volume or any volume other than the selected profile's own." This is what `checkVolumeInspect` and `checkComposeConfig` enforce.
- Recovery commands: "MUST run against the selected profile's Compose project … and its `grimoire` database only." The "MUST NOT touch the owner's project" tail is dropped, and the scenario says no other project's containers or volumes change.
- Rollback: "neither path touches another Compose project", and its scenario says no volume outside `grimoire-app` is used.
- Topology: "MUST NOT reference an external volume or a volume of any other Compose project", with the scenario renamed "Use only the project's own volumes".
- Validation: the "Verify a clean started stack" scenario drops the owner-volume clause. Its other "Validate while the application is running" scenario already covers `grimoire-app`.

### 3. Code and tests

- `stack.mjs`: remove the three `PROTECTED_*` exports, `PROTECTED_BASELINE` and `STATE_DIRECTORY`, `recordProtectedBaseline` and its call, the `protectedBefore` read, the owner-volume `verify` check, the owner sentence of the header comment, and the owner clause of the `isDeniedVolumeName` comment. `isDeniedVolumeName` keeps refusing a non-string name and, in `validate`, every `grimoire-app-` name. `checkComposeConfig` drops its owner bind-source check; `checkServiceMount` already refuses any bind outside the allowlist, and the generic bind test loop already covers a `/var/lib/docker/volumes/<name>/_data` source. `volumeIdentity` and `inspectVolume` stay: `wipeStackVolumes` uses both.
- `perf/lib/docker.mjs`: remove `isDeniedContainerName` and the protected checks; `checkContainer` keeps the project-label and running checks. The plan modules drop the `protectedNote` and the "protected `grimoire` project" doc comments, and the three `perf.mjs` header comments drop the protected-project clause.
- `operations-evidence/lib/containers.mjs`: remove `DENIED_CONTAINER_NAMES`; `DENIED_PROJECTS` keeps only `grimoire-app`.
- Tests that exist only for the owner names are deleted: `denies the owner volume and every grimoire_ volume` (its `undefined` assertion moves to the profile test), `refuses a bind mount that reaches into the owner volume`, `refuses the owner volume even with forged labels`, and the owner-prefix assertion in the profile test. The profile test's `notEqual(profile.project, 'grimoire')` stays, since a default Compose project name must never be a profile's.
- Tests that used the owner names as a convenient foreign value keep their intent:
  - `refuses a volume that resolves to the owner volume` becomes a foreign volume name that fails the expected-name check, with no `denied name` assertion;
  - the cache-volume test keeps its renamed-volume leg and drops its `denied name` assertion;
  - `refuses extra volumes and foreign volume mounts` uses a neutral foreign volume name;
  - the perf container test keeps its stopped-container assertion and a `grimoire`-project assertion (refused by the label check), and drops the name, volume, and `isDeniedContainerName` assertions;
  - the perf plan tests still refuse project `grimoire`, now matching the "runs only against grimoire-validate" message;
  - the operations-evidence tests still refuse a container of another project (now a neutral `other` project), on the project-label and name-prefix checks.
- `refuses the owner volume even with forged labels` becomes `the validate profile refuses the app data volume even with forged labels`, so the denylist branch of `checkVolumeInspect` keeps a test: an app data volume whose labels are forged to the validate project is refused on its name alone.

### 4. Ownership, slices, and archive

One contributor (this session) owns every file in the proposal's Impact. Commits: the approved plan; the implementation with docs, tests, evidence, and task state; then, after validation and review, the archive move and the main-spec sync together. Archive is normal spec sync: the delta is enduring.

## Risks / Trade-offs

- **[A volume named `grimoire_postgres-data` reappears]** → Nothing in the stack names it, and the positive guards in Decision 1 refuse to delete, mount, or exec into anything outside the selected profile. Accepted.
- **[Weaker defense in depth]** The `grimoire_` prefix denial was a second line behind the exact-name check. → The exact-name and label checks are the real guard; a prefix rule for a project that no longer exists only hides that.

## Migration Plan

None. Rollback is a revert.

## Open Decisions

None.

## Plan Review Evidence

### Round 1 (2026-11-25)

Independent reviewer (general-purpose subagent, read-only). No material findings: the delta word-diffs against the main spec only at the intended clauses, every `grimoire-app` protection stays, the restated generic boundaries hold in `checkComposeConfig`, `checkServiceMount`, `checkVolumeInspect`, and `wipeStackVolumes`, and a read-only `docker volume ls` / `docker ps -a` shows no `grimoire_*` volume or `grimoire` project. Minor findings, all incorporated:

- the closeout grep was too narrow → task 2.4 now also searches `PROTECTED_`, "protected project", "protected volume", and owner wording;
- deleting the whole perf protected test would lose the only stopped-container assertion → Decision 3 keeps it;
- the cache-volume `denied name` leg and the owner-volume `denied name` assertion would fail, and the `notEqual(profile.project, 'grimoire')` assertion was unaddressed → Decision 3 names each;
- `volumeIdentity` and `inspectVolume` stay (used by `wipeStackVolumes`) → stated;
- task 3.3 did not commit the archive move and spec sync together → fixed in Decision 4 and the task;
- the import date was 2026-11-24 and 2026-11-25 → fixed.

## Implementation Review Evidence

### Round 1 (2026-11-25)

Independent reviewer (general-purpose subagent, read-only; ran the six node unit test files, 348 tests, all passing). No material findings: the diff matches Decision 3, no guard protecting `grimoire-app` or `grimoire-validate` is weakened, no dead code or broken references remain, and the closeout grep's only hits are in the main spec the archive sync rewrites. Minor findings, all fixed:

- the rewritten forged-labels stack test kept the genuine `grimoire-app` labels → its labels are now forged to the validate project and disposable value, and it asserts that only the name is refused (Decision 3 records the rewrite);
- the operations-evidence tests use a neutral `other` project, not `grimoire` → Decision 3's wording now matches;
- `checkAppContainer`'s doc comment still said "denied name" → now "denied project";
- tasks and evidence unfilled → filled with this commit.

Implementation review closed at Round 1 with no material findings.

## Verification Evidence

### Whole Gate (2026-11-25, task 3.1)

`pnpm validate` passed in 9m32s: format, Release build, frontend checks, .NET tests (Grimoire.Server.IntegrationTests 4243 passed, Grimoire.Server.Tests 437 passed, Grimoire.GameRules.Tests 808 passed, none failed), EF pending-model checks, Playwright e2e, script tests, the image build, and the `grimoire-validate` stack start, verify (29/29 checks, with no owner-volume check), restart gates, and stop. `pnpm check:naming`, `check:openspec`, and `check:docs` pass. The review fixes that followed touched only the stack unit test and a doc comment; `node --test scripts/stack/stack.test.mjs` passes 185 tests after them. The closeout grep finds hits only in `openspec/specs/delivery-and-operability/spec.md`, which the archive sync rewrites.
