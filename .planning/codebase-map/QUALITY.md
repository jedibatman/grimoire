# Quality Map

## Test Shape

Test root: `src/test`

Coverage types visible in the repo:

- context tests
  - `src/test/grimoire/*`
- controller tests
  - `src/test/grimoire_web/controllers/*`
- LiveView tests
  - `src/test/grimoire_web/live/*`
- unit tests for protocol-like or helper behavior
  - `src/test/grimoire_web/unit/*`
- shared fixtures/support
  - `src/test/support/*`
- Playwright e2e
  - `e2e/*`

Current strength:

- product-critical browser and API flows are covered from multiple layers
- recent catalog, pricing, variation, and locale work has both browser and API
  assertions

## Validation and Delivery Gates

Primary gate: `mix precommit`

What it enforces:

- code formatting
- compile with warnings treated as errors
- Credo strict
- full ExUnit suite

Other quality tooling:

- OpenAPI spec generation/checking through app code
- Playwright browser coverage
- Docker build/runtime verification through docs and local workflow

## Migration Discipline

Schema changes are handled through Ecto migrations under `src/priv/repo/migrations`.

Observations:

- the project is willing to do data-shaping migrations, not just schema-only
  migrations
- recent examples include collection-model reshaping and locale preference
  introduction
- the codebase expects migrations to stay aligned with browser/API behavior in
  the same change

Risk-aware note:

- some migrations are substantive enough that they need explicit operational
  thinking, not just correctness in a local test database

## Documentation Discipline

The repo’s norms are strong and explicit:

- `README.md` is expected to reflect current behavior
- `docs/architecture.md` is updated alongside architectural changes
- public modules are expected to carry `@moduledoc`
- public context functions are expected to carry `@doc`

Observed quality signal:

- the project keeps docs unusually close to implementation for an early-stage
  app
- roadmap and architecture notes are treated as living artifacts

## Maintainability Positives

- contexts are named clearly and align with product concerns
- LiveView-first browser flow keeps the UI close to domain logic
- router boundaries are explicit and readable
- auth/session plumbing is centralized instead of spread through ad hoc helpers
- catalog presentation logic is consolidated in `CardPresentation`
- grouped-summary collection behavior is centralized in `Collection`

## Maintainability Liabilities

- `src/lib/grimoire/catalog.ex` is a large, high-responsibility module
- `src/lib/grimoire_web/live/catalog_live/show.ex` is a dense UI file carrying
  substantial business presentation logic
- the app still mixes “domain boundary” and “current provider shape” in several
  places even though the roadmap now calls for provider-neutrality later
- LiveView files carry a lot of formatting and selection logic that may become
  harder to reason about as more product surfaces are added

## Test and Fixture Observations

- fixture helpers are heavily used and increasingly sophisticated, especially
  for catalog/import-backed tests
- this is productive, but it raises the chance of fixture drift if the domain
  model changes quickly
- MTG catalog tests are grounded in realistic data shape rather than trivial
  toy records, which improves confidence

## Quality Hotspots Worth Watching

- import behavior and data migrations
- locale/session interactions across browser, API, and email
- print grouping/variation logic
- collection grouped-summary updates and merge behavior
- OpenAPI contract drift as additive fields continue to accumulate

## Overall Assessment

The repo has stronger-than-average delivery hygiene for its stage:

- real tests
- meaningful docs
- warnings-as-errors
- Docker-conscious workflows

The main quality risk is not lack of discipline. It is concentration of
complexity in a few central files that are becoming strategic bottlenecks.
