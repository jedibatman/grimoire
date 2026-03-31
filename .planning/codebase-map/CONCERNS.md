# Risks and Concerns Map

## Executive View

The codebase is disciplined, but a few areas are likely to create future drag:

- large central modules accumulating multiple responsibilities
- operational sensitivity around MTG import and data reshaping
- upstream-source dependency concentration
- product complexity rising faster than explicit subsystem boundaries

## Technical Risks

### 1. Catalog import complexity is concentrated

Primary file: `src/lib/grimoire/catalog.ex`

Why it matters:

- import lifecycle
- sync/bootstrap orchestration
- search behavior
- display-print selection
- print grouping
- variation normalization

all live in one context module.

Risk:

- seemingly local changes to MTG behavior can affect import performance,
  search relevance, display-print choice, or browser/API readiness

Suggested follow-up:

- split import/sync orchestration from read/query behavior
- give print-family logic a smaller dedicated home

### 2. Catalog detail UI has become a logic-heavy LiveView

Primary file: `src/lib/grimoire_web/live/catalog_live/show.ex`

Why it matters:

- it now holds layout logic, legality rendering, print family rendering,
  hover-preview behavior, localized pricing, flavor-name handling, and multiple
  display-state decisions

Risk:

- UI cleanup work can accidentally mutate product logic
- test coverage helps, but readability pressure will keep rising

Suggested follow-up:

- extract more pure presentation helpers or function components
- reduce duplication between browser rendering and JSON shaping where possible

### 3. Provider neutrality is planned, but not yet real

Current state:

- Scryfall is the active source for metadata, images, and market prices
- the roadmap documents a future provider split, but current implementation is
  still Scryfall-first in core catalog behavior

Risk:

- the later migration cost can still grow if new fields/features continue to
  depend on raw Scryfall semantics

Suggested follow-up:

- enforce source-neutral internal DTOs before more catalog surface area is added

### 4. Collection semantics are more complex than they look

Current shape:

- one row per physical copy
- grouped summaries for browser/API
- bulk edits resize or replace copy groups
- valuation is derived after grouping

Risk:

- grouped-summary bugs can appear as silent data-shaping bugs, not just UI bugs
- race conditions or future concurrent edits may become harder to reason about

Suggested follow-up:

- document invariants for grouped summaries
- consider explicit representative/group keys if the model grows further

## Operational Risks

### 1. MTG import remains a heavyweight operation

Even after recent Docker improvements, catalog bootstrap/sync is still one of
the most operationally sensitive flows in the repo.

Risks:

- long-running imports
- resource usage spikes
- partial import states
- difficult debugging when containers are removed or logs are lost

Suggested follow-up:

- improve progress/status visibility
- consider background job orchestration later
- keep import telemetry and status richer than a simple start/completed flag

### 2. Local and Docker workflows are now cleaner, but more opinionated

`docker-compose.yml` has separate `app-init`, `catalog-bootstrap`, and
`catalog-sync` services.

Risk:

- if docs, compose behavior, and Mix aliases drift apart, onboarding gets
  confusing quickly

Suggested follow-up:

- keep Docker commands, README instructions, and any browser empty-state guidance
  in lockstep

### 3. Email and locale behavior are still shallow

Locale plumbing now exists for browser/API/account email context, but the app
still has:

- English-only content
- text emails
- minimal locale-sensitive mail output today

Risk:

- later product expectations may outgrow the current lightweight localization
  approach

Suggested follow-up:

- treat today’s locale work as formatting infrastructure, not completed i18n

## Architectural Debt

### 1. Context boundaries are good, but internal boundaries inside those contexts are weaker

Examples:

- import vs query in `Catalog`
- persistence vs grouping vs valuation in `Collection`
- session renewal vs auth policy vs locale/session persistence in `UserAuth`

Debt type:

- the repo has strong top-level module names, but some of those modules are
  becoming mini-subsystems internally

### 2. Presentation shaping is split between domain helpers and web-layer helpers

Current state:

- `CardPresentation` carries a lot of normalized display logic
- LiveViews/controllers still do additional shaping

Debt type:

- not wrong, but prone to “where does this logic belong?” ambiguity

### 3. API contract growth could become uneven

The API keeps raw machine fields and adds display-oriented fields.

Risk:

- additive display fields are useful, but over time they can make payloads
  denser and harder to reason about unless the boundaries stay explicit

## Likely Future Pressure Points

- pricing and valuation sophistication
- market-fit-driven monetization work
- provider-neutral catalog ingestion
- more detailed collection analytics
- async/background job infrastructure
- richer account and preference settings
- possible multi-game expansion beyond MTG

## Suggested Investigation Areas

### Near term

- split `Catalog` import code from read/query code
- carve presentation-heavy logic out of `CatalogLive.Show`
- document grouped-summary collection invariants
- add better import observability

### Mid term

- introduce explicit provider contracts before another major catalog feature wave
- separate valuation-provider concerns from catalog metadata concerns
- review API display-field sprawl and naming conventions

### Long term

- decide whether the single Phoenix app remains the right deployment shape once
  imports, pricing, and analytics become materially heavier
- revisit background jobs and workflow orchestration

## Bottom Line

The main danger in this repo is not disorder. It is success: the project is
coherent enough that more features will keep landing in the same few modules
unless boundaries are strengthened on purpose.
