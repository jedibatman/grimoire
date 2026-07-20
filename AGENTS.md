# Grimoire Working Notes

This repository is a Phoenix 1.8 application for a personal trading-card collection manager. The codebase is being shaped as LiveView-first, Postgres-first, Docker-first, and OIDC-first.

## Working Rules

- Use `mix precommit` before handing off work and fix the failures instead of bypassing them.
- Prefer `Req` for HTTP requests; avoid `httpoison`, `tesla`, and raw `httpc`.
- Keep documentation and infra in sync with the app shape.
- Do not revert unrelated changes made by the user or another agent.
- Keep repository references relative in docs and comments. Do not publish local machine paths.
- Keep Phoenix source under `src/`; new app code belongs in `src/lib`, tests in `src/test`, config in `src/config`, and app-owned assets or `priv` contents in `src/assets` and `src/priv`.

## OpenSpec Governance

- Use bounded changes under `openspec/changes/**` as the sole authority for active scope, requirements, design, tasks, and task status. After normal sync, `openspec/specs/**` is the normative current-capability authority; Git remains raw implementation history and authentic OpenSpec archives are structured change history.
- Treat the legacy planning corpus covered by `openspec/legacy-planning-manifest.sha256` as frozen, deletion-only, non-authoritative evidence. Do not create a bespoke owner plan, roadmap ledger, parallel task checklist, or fabricated retroactive archive as active authority.
- Record explicit scope and ownership for each bounded change. Changes that affect behavior, public contracts, schema/data, security/identity, architecture/dependencies, CI/governance, or a multi-file migration are nontrivial; typo-only, formatting-only, link-only, and mechanical current-state corrections without requirement or task impact are trivial.
- Give every nontrivial change at least one independent plan review before apply and at least one independent implementation/evidence review before archive. Add targeted review lanes when the approved design requires them, and fix and rereview material findings until no material feedback remains.
- Assign concurrent contributors explicit, disjoint file, feature, or aggregate ownership. Contributors must not revert one another; while multiple contributors are active, the orchestrator alone updates shared task ledgers and commits.
- Commit each independently valid slice with its implementation, required evidence, and task-checkbox state together so changes remain reviewable.
- Archive enduring capability changes with normal spec sync. Use `--skip-specs` only when the approved design declares the entire change transient or disposable and assigns no enduring capability delta; commit the archive move and any generated main-spec mutation together after validation and review.

## Phoenix Rules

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
- The same Phoenix app hosts the browser UI, the REST API, and the first-party OIDC provider.
- Authorization stays internal: scope checks and ownership checks belong to the app, not the upstream identity provider.
- The REST API must stay versioned and documented.
- Prefer explicit OAuth scope checks in plugs/controllers for API routes.
- Prefer authenticated linking flows over heuristics when reconciling identities.
- Manual client registration is acceptable in this phase; prioritize clarity over self-service admin surfaces.

## Docker and CI

- `docker-compose.yml` is the default local entry point.
- Keep the `Dockerfile`, compose file, and GitHub Actions workflow aligned with the Phoenix stack.
- CI should cover formatting, compilation, tests, docs generation, a Docker build, and the OIDC interoperability smoke path.

## Documentation Expectations

- New public modules should have `@moduledoc`.
- New public context functions should have `@doc`.
- When API or auth behavior changes, update both `README.md` and `docs/architecture.md` in the same change.
- When routes are added, explain their router pipeline and auth boundary in code review or handoff notes.
