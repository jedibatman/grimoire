# Codebase Map

This folder is a planning-oriented map of the Grimoire repository.

Use it as the quick-entry set before changing major features, data flow, or
delivery infrastructure.

## Documents

- [TECH.md](TECH.md)
  - Runtime stack, framework choices, local/dev tooling, Docker topology,
    dependencies, and external services.
- [ARCHITECTURE.md](ARCHITECTURE.md)
  - Contexts, router boundaries, auth/session flow, catalog and collection
    data flow, and browser/API structure.
- [QUALITY.md](QUALITY.md)
  - Test shape, validation and tooling, migration discipline, documentation
    expectations, and maintainability observations.
- [CONCERNS.md](CONCERNS.md)
  - Technical and operational risks, current debt, future pressure points, and
    recommended investigation areas.

## Fast Orientation

- Main app code lives under `src/lib`.
- Tests live under `src/test`.
- Config and `priv` content live under `src/config` and `src/priv`.
- The app is one Phoenix deployable that hosts:
  - browser UI
  - REST API
  - first-party OAuth2/OIDC provider
- Current MTG catalog source is Scryfall-backed bulk import into Postgres.
- Current collection model is per-copy in storage and grouped-summary in the
  browser/API.
- Default local entrypoint is `docker-compose.yml`.

## Start Here When...

- You need stack or environment context: read [TECH.md](TECH.md).
- You need to know where a feature belongs: read [ARCHITECTURE.md](ARCHITECTURE.md).
- You need to assess change risk or test coverage: read [QUALITY.md](QUALITY.md).
- You need roadmap hazards or likely failure areas: read [CONCERNS.md](CONCERNS.md).
