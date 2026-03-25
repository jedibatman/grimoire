# Grimoire Working Notes

This repository is a Phoenix 1.8 application for a personal trading-card collection manager. The codebase is being shaped as LiveView-first, Postgres-first, Docker-first, and OIDC-first.

## Working Rules

- Use `mix precommit` before handing off work and fix the failures instead of bypassing them.
- Prefer `Req` for HTTP requests; avoid `httpoison`, `tesla`, and raw `httpc`.
- Keep documentation and infra in sync with the app shape.
- Do not revert unrelated changes made by the user or another agent.
- Keep repository references relative in docs and comments. Do not publish local machine paths.
- Keep Phoenix source under `src/`; new app code belongs in `src/lib`, tests in `src/test`, config in `src/config`, and app-owned assets or `priv` contents in `src/assets` and `src/priv`.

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
