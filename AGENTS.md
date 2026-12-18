# Grimoire Working Notes

TL;DR: Grimoire is a personal trading-card collection manager: one ASP.NET Core web app with a Vue 3 frontend and PostgreSQL 16, run locally through Docker Compose, and a native iPhone app under `src/ios`, built and installed from Xcode, both governed by OpenSpec. Run `pnpm validate` before handoff, keep docs in step with the code, and never touch the `grimoire-app` project's data without the owner's say-so.

## Working Rules

- Use `pnpm validate` for backend and frontend changes and before repository-wide handoff. Fix failures instead of bypassing them.
- Run `pnpm ios:test` on a Mac for changes under `src/ios` or `scripts/ios`; `pnpm validate` and CI do not run Xcode. The [iOS development guide](docs/development/ios.md) has the commands.
- Keep documentation and infra in sync with the app shape.
- Do not revert unrelated changes made by the user or another agent.
- Keep repository references relative in docs and comments. Do not publish local machine paths.
- Keep .NET source under `src/backend`, Vue source under `src/frontend`, Swift source under `src/ios`, the committed catalog seed bundle under `src/catalog-seed/mtg`, files more than one platform reads under `src/contracts/`, and .NET tests under root `tests/`. Repository-level build and package configuration may live at the root.
- The `grimoire-app` Compose project holds the owner's real data. Use the disposable `grimoire-validate` project (`--profile validate`) for tests, experiments, and tools, and never reset `grimoire-app` without the owner's approval.

## OpenSpec Governance

- Use bounded changes under `openspec/changes/**` as the sole authority for active scope, requirements, design, tasks, and task status. After normal sync, `openspec/specs/**` is the normative current-capability authority; Git remains raw implementation history and authentic OpenSpec archives are structured change history. The [documentation authority map](README.md#documentation) names the one owner of each kind of information.
- When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract governs and the document is a defect. Fix a mechanical correction with no requirement or task effect as a trivial change; route any other correction through an OpenSpec change. Never use a current document to introduce, widen, or relax a requirement.
- The retired planning corpus is permanently denied by the governance checker; do not recreate, copy, or cite it as authority. Do not create a bespoke owner plan, roadmap ledger, parallel task checklist, or fabricated retroactive archive as active authority.
- Record explicit scope and ownership for each bounded change. Changes that affect behavior, public contracts, schema/data, security/identity, architecture/dependencies, CI/governance, or a multi-file migration are nontrivial; typo-only, formatting-only, link-only, and mechanical current-state corrections without requirement or task impact are trivial.
- Give every nontrivial change at least one independent plan review before apply and at least one independent implementation/evidence review before archive. Add targeted review lanes when the approved design requires them, and fix and rereview material findings until no material feedback remains.
- Assign concurrent contributors explicit, disjoint file, feature, or aggregate ownership. Contributors must not revert one another; while multiple contributors are active, the orchestrator alone updates shared task ledgers and commits.
- Build concurrent changes the way [Parallel Changes](docs/development/parallel-changes.md) describes: declare each change's files in its `write-set.json`, claim them on `main` with `pnpm change:claim`, build on a `change/<name>/<part>` branch in its own worktree, and pass `pnpm check:write-set` before merging back. `main` is the one trunk.
- Commit each independently valid slice with its implementation, required evidence, and task-checkbox state together so changes remain reviewable.
- Archive enduring capability changes with normal spec sync. Use `--skip-specs` only when the approved design declares the entire change transient or disposable and assigns no enduring capability delta; commit the archive move and any generated main-spec mutation together after validation and review.

## Architecture Rules

- `User` is the canonical principal.
- External identities are linked through OIDC and are never merged by email alone. Prefer authenticated linking flows over heuristics when reconciling identities.
- Authorization stays internal: scope checks and ownership checks belong to the app, not the upstream identity provider.
- The REST API stays versioned and documented. Guard each API route with an explicit OAuth scope policy.
- Manual client registration is acceptable for now; prioritize clarity over self-service admin surfaces.

## Stack Rules

- Use the pinned .NET 11 SDK, ASP.NET Core, EF Core with Npgsql, and PostgreSQL 16. Keep EF Core and Npgsql on the 10.x line until a stable Npgsql EF Core 11 provider ships; [decision record 0004](docs/decisions/0004-dotnet-feature-first-modular-monolith.md) records that exception.
- Keep the backend as a feature-first modular monolith. Prefer explicit feature services and contracts over MediatR, generic repositories, AutoMapper, or a project per feature.
- The app creates and verifies only its own schema. `migrate` creates a table shape on a database without it, or verifies it exactly against the checked-in manifest, and never alters a shape it finds. The database guard refuses a database whose marker names another server or database, or an unmarked database whose `public` schema is not empty, and `migrate` refuses to run as a superuser. Do not use `EnsureCreated`.
- Build the iPhone app under `src/ios` with SwiftUI, in the Swift 6 language mode, for iOS 27. GRDB is its only third-party dependency; adding another needs a decision in an OpenSpec change's design. Keep code that is not a view or the app's composition in the local packages under `src/ios/Packages/`, and record usage events only from the app target.
- Use Vue 3 single-file components, Composition API, Vite, strict TypeScript, Vue Router for URL state, TanStack Query for server state, and generated OpenAPI types behind an app-owned API adapter.
- Add frontend state, form, styling, or component-system dependencies only when an approved feature demonstrates the need.
- Follow the [design system guide](docs/design/design-system.md) for interface work. Governed style values come from the foundation tokens or the allowed literals the guide lists; add a token to the foundations block of `src/frontend/src/app/styles.css` and to the guide together.
- Serve the release Vue build from ASP.NET Core; map API and health routes before the SPA fallback.

## Docker and CI

- `compose.yml` is the stack entry point, driven by `scripts/stack/stack.mjs` through the root `pnpm` scripts.
- Keep `Dockerfile` and the Compose topology aligned with the app they run.
- CI runs the governance (OpenSpec, docs, naming), format, build, test, generated-contract, frontend, browser/accessibility, and image checks the main specs require, for each change that can affect them, and deploys nothing.

## Documentation Expectations

- When API or auth behavior changes, update both `README.md` and `docs/architecture.md`, and the owning `docs/development/**` or `docs/operations/**` guide when commands or recovery steps change, in the same change.
- List every current guide under `docs/` in [`docs/README.md`](docs/README.md); `pnpm check:docs` enforces it.
- When routes are added, explain their pipeline and auth boundary in code review or handoff notes.
