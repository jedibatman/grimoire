## Why

The owner's old Phoenix-era database container `grimoire-db-1` and its volume `grimoire_postgres-data`, in the Compose project `grimoire`, were deleted on 2026-11-25. The `delivery-and-operability` main spec, the stack script, the performance tools, the operations evidence, and three guides still name them as live data to protect. `pnpm validate` even runs a check that now always reports "not present on this machine". The guard now protects nothing and tells readers the volume still exists.

## What Changes

- **Retire the guard entirely** (design Decision 1). Drop every rule, check, and sentence that names the `grimoire` project, `grimoire-db-1`, or `grimoire_postgres-data` as something to protect. Nothing is reworded as "if present".
- **Spec:** the `delivery-and-operability` requirements "Local Reset and Recovery Boundaries", "Repeatable Local Topology", and "Compact Validation Gate" lose their owner-volume clauses. Where a clause also stated a real boundary, it is restated generically: reset deletes only the selected profile's own volumes, recovery commands run only in the selected project, and the topology references no external volume and no other project's volume. The scenario "Leave the owner's existing data alone" becomes "Use only the project's own volumes".
- **Stack script (`scripts/stack/stack.mjs`):** remove `PROTECTED_PROJECT`, `PROTECTED_CONTAINER`, `PROTECTED_VOLUME`, `PROTECTED_BASELINE`, `recordProtectedBaseline` and its call in `start`, the `grimoire_` prefix in `isDeniedVolumeName`, the bind-source check for the owner volume in `checkComposeConfig`, and the owner-volume `verify` check. The `validate` profile's `grimoire-app-` denial stays.
- **Performance tools and operations evidence:** drop the protected-name, protected-project, and protected-volume checks and messages. Both keep refusing every project but `grimoire-validate`, and the operations evidence keeps refusing `grimoire-app` by name.
- **Tests and docs:** update the stack, performance, and operations-evidence tests; `scripts/perf/README.md`, `scripts/operations-evidence/README.md`, `docs/development/development.md`, `docs/architecture.md`, and `docs/operations/operations.md`.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: "Local Reset and Recovery Boundaries", "Repeatable Local Topology", and "Compact Validation Gate" stop naming the deleted owner project and volume.

## Impact

- **Scripts:** `scripts/stack/stack.mjs`, `scripts/stack/stack.test.mjs`, `scripts/perf/lib/docker.mjs`, `scripts/perf/lib/docker.test.mjs`, `scripts/perf/{decks,analytics,playtest}/lib/plan.mjs`, their `perf.mjs` header comments and `*-perf.test.mjs` files, `scripts/operations-evidence/lib/containers.mjs`, and `scripts/operations-evidence/operations-evidence.test.mjs`.
- **Docs:** `scripts/perf/README.md`, `scripts/operations-evidence/README.md`, `docs/development/development.md`, `docs/architecture.md`, `docs/operations/operations.md`.
- **Unchanged:** the app, its schema, `compose.yml`, the `grimoire-app` and `grimoire-validate` profiles, the users check before reset, and every guard that protects `grimoire-app`. Archived changes keep their historical wording.
