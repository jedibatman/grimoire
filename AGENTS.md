# Grimoire Working Notes

This repository contains the current Phoenix 1.8 implementation of a personal trading-card collection manager and an OpenSpec-governed migration to a .NET 11 backend with a Vue 3 frontend. Phoenix is frozen reference behavior unless an active OpenSpec change explicitly authorizes a legacy edit; target implementation proceeds directly without a Phoenix proxy or session/token bridge.

## Working Rules

- Use `mix precommit` for Phoenix changes and before repository-wide handoff; use `pnpm target:validate` for .NET/Vue changes. Fix failures instead of bypassing them.
- Prefer `Req` for HTTP requests; avoid `httpoison`, `tesla`, and raw `httpc`.
- Keep documentation and infra in sync with the app shape.
- Do not revert unrelated changes made by the user or another agent.
- Keep repository references relative in docs and comments. Do not publish local machine paths.
- Keep Phoenix source under `src/`; Phoenix code belongs in `src/lib`, tests in `src/test`, config in `src/config`, and Phoenix-owned assets or `priv` contents in `src/assets` and `src/priv`.
- Keep target .NET source under `src/backend`, target Vue source under `src/frontend`, and target .NET tests under root `tests/`. Repository-level target build and package configuration may live at the root when required by the approved bootstrap design.

## OpenSpec Governance

- Use bounded changes under `openspec/changes/**` as the sole authority for active scope, requirements, design, tasks, and task status. After normal sync, `openspec/specs/**` is the normative current-capability authority; Git remains raw implementation history and authentic OpenSpec archives are structured change history. The [documentation authority map](README.md#documentation) names the one owner of each kind of information.
- When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract governs and the document is a defect. Fix a mechanical correction with no requirement or task effect as a trivial change; route any other correction through an OpenSpec change. Never use a current document to introduce, widen, or relax a requirement.
- The retired legacy planning corpus is permanently denied by the governance checker; do not recreate, copy, or cite it as authority. Do not create a bespoke owner plan, roadmap ledger, parallel task checklist, or fabricated retroactive archive as active authority.
- Record explicit scope and ownership for each bounded change. Changes that affect behavior, public contracts, schema/data, security/identity, architecture/dependencies, CI/governance, or a multi-file migration are nontrivial; typo-only, formatting-only, link-only, and mechanical current-state corrections without requirement or task impact are trivial.
- Give every nontrivial change at least one independent plan review before apply and at least one independent implementation/evidence review before archive. Add targeted review lanes when the approved design requires them, and fix and rereview material findings until no material feedback remains.
- Assign concurrent contributors explicit, disjoint file, feature, or aggregate ownership. Contributors must not revert one another; while multiple contributors are active, the orchestrator alone updates shared task ledgers and commits.
- Commit each independently valid slice with its implementation, required evidence, and task-checkbox state together so changes remain reviewable.
- Archive enduring capability changes with normal spec sync. Use `--skip-specs` only when the approved design declares the entire change transient or disposable and assigns no enduring capability delta; commit the archive move and any generated main-spec mutation together after validation and review.

## Phoenix Rules

These rules apply only when an active change explicitly edits the frozen Phoenix reference implementation.

- LiveView templates should begin with `<Layouts.app flash={@flash} current_scope={@current_scope}>`.
- `phx.gen.auth` provides `current_scope`, not `current_user`.
- Use `@current_scope.user` in templates and LiveViews.
- Keep authenticated LiveViews inside the existing `live_session :require_authenticated_user` block.
- Keep session-aware public LiveViews inside the existing `live_session :current_user` block.
- Use `<.input>` from `core_components.ex` for form fields and `<.icon>` for icons.
- When auth-related routes are added, explain which pipeline and `live_session` they live in and why.

## Architecture Rules

- `User` is the canonical principal.
- External identities are linked through OIDC and should never be auto-merged by email alone.
- The current Phoenix reference app hosts the current browser UI, REST API, and first-party OIDC provider on its own local origin.
- The .NET/Vue target runs independently on its own local origin until one final cutover. It must not proxy Phoenix, translate legacy sessions/tokens, or claim canonical route ownership before that cutover.
- Authorization stays internal: scope checks and ownership checks belong to the app, not the upstream identity provider.
- The REST API must stay versioned and documented.
- Prefer explicit OAuth scope checks in plugs/controllers for API routes.
- Prefer authenticated linking flows over heuristics when reconciling identities.
- Manual client registration is acceptable in this phase; prioritize clarity over self-service admin surfaces.

## Target Stack Rules

- Use the pinned .NET 11 SDK, ASP.NET Core, EF Core with Npgsql, and PostgreSQL 16. Keep EF Core and Npgsql on the 10.x line until a stable Npgsql EF Core 11 provider ships; [decision record 0004](docs/decisions/0004-dotnet-feature-first-modular-monolith.md) records that exception.
- Keep the backend as a feature-first modular monolith. Prefer explicit feature services and contracts over MediatR, generic repositories, AutoMapper, or a project per feature.
- Legacy mappings against the preserved database stay read-only. A feature may write an adopted product table only on a database whose `grimoire_platform.target_database_marker` matches the current server and database, stamped `created` by the target's own create path or `adopted` by an explicit `--adopt-existing-identity` run, and only after the manifest create-or-verify step passes. Keep legacy-product EF mappings separate from target-owned platform migrations. Do not use `EnsureCreated` against adopted legacy objects.
- Use Vue 3 single-file components, Composition API, Vite, strict TypeScript, Vue Router for URL state, TanStack Query for server state, and generated OpenAPI types behind an app-owned API adapter.
- Add frontend state, form, styling, or component-system dependencies only when an approved feature demonstrates the need.
- Serve the release Vue build from ASP.NET Core; map target API and health routes before the SPA fallback.

## Docker and CI

- `docker-compose.yml` remains the current Phoenix reference entry point until final cutover. `compose.target.yml` is the target-stack entry point while the rewrite is in progress.
- Keep each Dockerfile and Compose topology aligned with the stack it runs; do not make the target image depend on a running Phoenix application.
- CI should retain Phoenix validation while adding the target format/build/test, generated-contract, frontend, browser/accessibility, and image checks owned by active changes. Neither path deploys anything.

## Documentation Expectations

- New public Phoenix modules should have `@moduledoc`.
- New public Phoenix context functions should have `@doc`.
- When API or auth behavior changes, update both `README.md` and `docs/architecture.md`, and the owning `docs/development/**` or `docs/operations/**` guide when commands or recovery steps change, in the same change. Add any new guide, with a unique basename, to the `mix.exs` docs extras.
- When routes are added, explain their router pipeline and auth boundary in code review or handoff notes.
