## Why

Grimoire cannot begin a multi-child modernization safely while bespoke planning files and an unpinned global OpenSpec installation can compete with the active change ledger. Repository-local, executable governance must make OpenSpec the sole structured work authority before any runtime implementation child proceeds.

## What Changes

- Pin OpenSpec 1.4.1 in the repository, require Corepack pnpm 10.17.1, and execute the verified project package rather than a same-named global binary.
- Validate every active change and every main capability strictly and non-interactively in local checks and CI.
- Freeze the explicitly dispositioned legacy planning corpus against a permanent compiled eight-path/hash baseline while permitting deletion only; require the temporary manifest to match that baseline and transition automatically to permanent zero-exception enforcement when the manifest is removed by the documentation-curation child.
- Declare OpenSpec authority, bounded-child ownership, independent plan and implementation review, disjoint concurrent ownership, coherent periodic commits, and normal-sync versus design-declared `--skip-specs` archive semantics in `AGENTS.md`.
- Remove vestigial ignore entries for absent bespoke planning tools.

## Capabilities

### New Capabilities

- `openspec-change-governance`: Repository-pinned OpenSpec validation, deletion-only legacy freeze, structured-work authority, review/concurrency/commit policy, and explicit archive semantics.

### Modified Capabilities

<!-- No main OpenSpec capabilities exist yet. -->

## Impact

- Affected tooling: `package.json`, `pnpm-lock.yaml`, and a repository governance checker with Node tests.
- Affected policy and validation: `AGENTS.md`, `.gitignore`, `.github/workflows/ci.yml`, and an exact legacy manifest under `openspec/`.
- No application runtime, database, Docker topology, credentials, routes, or product behavior changes in this child.
