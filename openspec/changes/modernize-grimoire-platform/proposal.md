## Status

**Active; re-scoped 2026-11-24.** The program began on 2026-07-20 as a migration from the Elixir/Phoenix app to a .NET 11 and Vue 3 app. Since 2026-11-24 the repository is one app: `establish-canonical-app` deleted the old app (readable at the Git tag `phoenix-final`), made the app create and own its database, and imported the owner's identity, catalog, and collection data into the `grimoire-app` project. What remains is three feature children, the retirement of the import tool, and an owner decision on the old data stores. Design section "Re-scope (2026-11-24)" has the details; `tasks.md` holds the current state.

## Why

Grimoire's old Phoenix app coupled its browser UI, public API, identity provider, background work, and a large rules engine, and its bespoke planning corpus mixed intent, stale status, and history. The program put OpenSpec in charge of change tracking, baselined current behavior, and rebuilt the app on .NET 11 and Vue 3 through bounded child changes. The umbrella keeps the child boundaries, the program-wide rules, and the owner decisions in one place until the last child archives.

## What Changes

Done (history):

- OpenSpec governs all active work; the bespoke planning corpus is deleted and frozen out.
- Current behavior was baselined into eight stack-neutral capabilities before rebuilding.
- The app runs as one .NET 11 modular monolith with a Vue 3 + Vite frontend, served from one image by local Compose, with its own identity provider, catalog, ingestion and jobs, collection, and rules library.
- The app creates and verifies its own database schema, and the owner's identity, catalog, and collection data arrived once through the import tool (2026-11-24). Old sessions, tokens, and OAuth clients were never carried over; the owner signed in again.
- The Phoenix app and its tooling are deleted; current docs describe one app.

Remaining:

- Archive `migrate-analytics`, `migrate-decks-and-import`, and `migrate-commander-playtesting`, each importing its own table groups once, or recording the owner's skip, before it archives.
- The last import-owning child to archive deletes `tools/data-import/`, removes the "One-Time Data Import" requirement, and removes the tool's other references, after the owner confirms every group.
- Record the owner's decision on the retained old data stores (design Open Decisions, P-OD-1), and carry it out only if the owner approves.
- Final validation, broad review, and archive with `--skip-specs`.

Retired on 2026-11-24, with reasons in the design: the in-place cutover (`cut-over-and-retire-phoenix`, tasks 6.1–6.4), replaced by `establish-canonical-app`; and the old-secret purge (`purge-legacy-auth-secrets`, tasks 7.1–7.2), because the app never received those secrets and the remaining copies sit in stores the owner keeps and in backups the owner made outside Git.

## Capabilities

### New Capabilities

- `modernization-program-contract`: a transient contract for child ownership, the old-behavior reference rule, the import tool's lifetime, retained owner stores, review and commits, and the archive mode. It never syncs: the umbrella archives with `--skip-specs`, and each child syncs the enduring capabilities it makes true.

### Modified Capabilities

None. Every enduring capability belongs to a child.

## Impact

- Remaining code and data scope lives in the three active children and their own write sets.
- The umbrella itself edits only `openspec/changes/modernize-grimoire-platform/**`, plus, in its archive commit, the current-document links that point at it (`README.md`).
- Owner data: nothing here starts, stops, writes, or deletes `grimoire-db-1`, `grimoire_postgres-data`, `grimoire-oidc-1`, the kept dumps under `.tmp/data-import/`, `tmp/backups/`, `.env`, or the backups made outside Git during the program, and nothing deletes or overwrites the existing `.tmp/` folders listed in P-OD-1, without the owner's explicit decision (P-OD-1). New output from import-tool runs (`.tmp/data-import/`) and validation runs (for example `.tmp/validate`, `.tmp/e2e`) is allowed.
- Repository-owner approval to run the program was recorded on 2026-07-20. Remote hosting, deployment, and production operations stay out of scope.
