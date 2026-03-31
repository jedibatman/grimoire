# Phase 01: Collection Tracking MVP - Research

**Researched:** 2026-03-31
**Domain:** Brownfield Phoenix LiveView collection UX, MTG print-confirmation flows, grouped collection read models
**Confidence:** MEDIUM

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions
- **D-01:** The default collection surface should be a hybrid summary-plus-list
  experience rather than a pure dense table or a gallery-first layout.
- **D-02:** The top summary area should show collection value, total copy count,
  and unique-card count by default.
- **D-03:** Collection rows should balance card identity and estimated value in
  the same row, instead of making either one overwhelmingly dominant.
- **D-04:** The default collection ordering should be name / identity first,
  with value-oriented sorting available as a secondary behavior rather than the
  default.
- **D-05:** The safest/default MTG add path remains the print-detail page.
- **D-06:** The concept-detail page may also allow adding the currently shown
  print directly when that displayed print is already the desired one; the user
  should not be forced into an extra navigation step just to reconfirm the same
  print.
- **D-07:** Selecting `Add this print` should always lead into the collection
  form rather than a quick-add save path.
- **D-08:** Catalog search remains concept-first, but it may expose faster
  actions when the displayed print is already obvious and trustworthy.
- **D-09:** If the selected print changes during the add flow, the add flow
  should restart against the new print instead of silently mutating the current
  form state.
- **D-10:** Current value should be one of the primary reasons to return in
  Phase 1, but it must remain framed as “worth now,” not as portfolio
  analytics.
- **D-11:** Collection-level value should appear on the collection home by
  default, with selective repetition on supporting surfaces rather than
  everywhere.
- **D-12:** Missing pricing should be explicit but calm, and the UI should
  distinguish missing finish from missing market price.
- **D-13:** Free Phase 1 includes total collection value and lightweight
  per-card value visibility, but not breakdowns, movers, or other analytic
  summaries.
- **D-14:** The phone experience should optimize first for quick add after
  acquisition.
- **D-15:** The mobile collection home should stay summary-first, not
  browse-first, while still keeping add actions obvious.
- **D-16:** The mobile add path should be a short guided flow rather than a
  single long form or aggressive quick-add.
- **D-17:** Phase 1 mobile add should support two explicit contexts:
  single-card add and pack add.
- **D-18:** Pack add should narrow search scope for the opened product but still
  feel lightweight rather than like a heavy wizard.
- **D-19:** The clearest Phase 1 success signal is repeat maintenance after new
  acquisitions.
- **D-20:** The strongest supporting signal is revisiting value surfaces tied to
  owned cards rather than generic catalog browsing.
- **D-21:** Instrumentation should be internal-only in Phase 1; it should not
  show activity mechanics or streak-style feedback to users.
- **D-22:** The minimum useful segmentation is acquisition context, device, and
  value intent, but the event model should stay simple enough that it does not
  become its own project.

### Claude's Discretion
- Exact visual treatment of summary cards, row density, and responsive
  typography
- The precise set of secondary collection-level surfaces that repeat total
  value
- Event naming conventions and storage shape, provided they preserve the chosen
  signal dimensions

### Deferred Ideas (OUT OF SCOPE)
None — discussion stayed within phase scope.
</user_constraints>

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|------------------|
| COL-01 | User can add owned MTG cards to their collection from the catalog | Existing concept-first catalog, print detail, and catalog-backed collection form already provide the base flow; planning should tighten default paths and mobile entry. |
| COL-02 | User can edit and remove owned cards after they are added | Existing grouped-summary edit/delete flows exist in LiveView and API; planning should preserve regrouping semantics and improve collection home UX. |
| COL-03 | User can track finish, condition, notes, and copy counts accurately | Existing schema, validations, and valuation status already model these fields; planning should keep these fields central and avoid quick-add shortcuts. |
| COL-04 | User can browse their collection as grouped summaries of identical copies | Existing grouped query and grouped-summary struct exist; planning should add summary cards, better ordering, and responsive row presentation. |
| CAT-01 | User can search and browse MTG cards concept-first | Existing Oracle-card browse/search surface is already concept-first; planning should avoid regressing into print-first search. |
| CAT-02 | User can confirm the exact print they own before adding it | Existing print detail and `catalog_print_id`-backed add form already enforce this; planning should keep print confirmation as the safest default. |
| CAT-03 | User can view print detail with the identifying metadata needed to reduce uncertainty | Existing print detail already exposes set, collector number, prices, release info, and variant state; planning should reuse rather than rebuild this surface. |
</phase_requirements>

## Project Constraints (from AGENTS.md)

- Run `mix precommit` before handoff.
- Prefer `Req` for HTTP requests.
- Keep source under `src/`, tests under `src/test`, config under `src/config`, assets under `src/assets`, and `priv` under `src/priv`.
- LiveView templates should begin with `<Layouts.app flash={@flash} current_scope={@current_scope}>`.
- Use `current_scope` / `@current_scope.user`, not `current_user`.
- Keep authenticated LiveViews inside the existing `live_session :require_authenticated_user` block.
- Use `<.input>` and `<.icon>` from `core_components.ex`.
- Keep `docker-compose.yml`, `Dockerfile`, and CI aligned with the app shape.
- If API or auth behavior changes, update `README.md` and `docs/architecture.md` in the same change.

## Summary

Phase 1 is a brownfield integration-and-polish phase, not a ground-up build. Grimoire already has the core collection domain, grouped-summary reads, catalog-backed MTG print identity, print-detail confirmation, per-card valuation status, authenticated LiveViews, and baseline CRUD/API coverage. The biggest planning job is deciding how to connect those pieces into the Phase 1 default experience without overbuilding.

The missing work is concentrated in four places: the default collection home does not yet match the summary-first/value-visible product decisions; the default collection ordering still follows recency instead of name/identity; the mobile add loop does not yet expose explicit single-card vs pack contexts; and there is no internal product-event layer for Phase 1 retention/value-intent signals.

**Primary recommendation:** plan Phase 1 as three slices: collection home and value read model, print-confirmation/add-flow polish, then mobile maintenance plus internal instrumentation.

## Standard Stack

### Core
| Library / Layer | Version | Purpose | Why Standard Here |
|-----------------|---------|---------|-------------------|
| Phoenix | 1.8.5 | Web app, router, controllers, LiveView host | Already the app shell and route/auth boundary. |
| Phoenix LiveView | 1.1.27 | Collection/catalog UI, server-rendered interactions | Existing collection and catalog surfaces are already LiveView-first. |
| Ecto SQL + Postgres | 3.13.5 / Postgres-first | Collection persistence, grouped reads, migrations | Existing collection grouping and valuation depend on queryable relational data. |
| DaisyUI + Tailwind CSS | vendored in `src/assets` | Existing component styling and responsive primitives | Already shapes buttons, tables, badges, forms, and layout tokens. |

### Supporting
| Library / Layer | Version | Purpose | When to Use |
|-----------------|---------|---------|-------------|
| ExUnit + Phoenix.LiveViewTest | built-in | Context, controller, and LiveView verification | Default for collection/catalog logic and LiveView flows. |
| Playwright | 1.58.2 | Browser/mobile workflow validation | Use for responsive phone flows and end-to-end add/edit maintenance loops. |
| OpenAPI Spex | 3.22.2 | Versioned REST contract | Use if Phase 1 changes card or catalog API behavior. |

### Alternatives Considered
| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| LiveView collection home | SPA/data-grid rewrite | Off-pattern for this repo and unnecessary for Phase 1. |
| Internal first-party instrumentation | External analytics SaaS | Conflicts with D-21 and adds product/ops scope Phase 1 does not need. |
| Lightweight pack context | Sealed-product / booster simulation model | Too heavy for Phase 1 and not supported by the current data model. |

## Current Brownfield Capabilities

- `src/lib/grimoire/collection.ex` already stores one physical copy per row, groups summaries on read, and attaches valuation metadata to grouped summaries.
- `src/lib/grimoire/collection/card.ex` already enforces MTG print identity through `catalog_print_id`, validates finish/condition/quantity, and prevents new MTG rows without an explicit selected print.
- `src/lib/grimoire/collection/valuation.ex` already distinguishes `:priced`, `:missing_finish`, and `:missing_price`, which directly supports D-12.
- `src/lib/grimoire_web/live/card_live/form.ex` already routes MTG adds through the collection form, supports print re-identification, and prevents silent fallback to manual MTG creation.
- `src/lib/grimoire_web/live/catalog_live/show.ex` already supports concept-first browse, print detail, and a direct add action from the currently shown print.
- `src/lib/grimoire_web/live/card_live/index.ex` already renders grouped collection rows with value, finish, condition, notes, and edit/delete actions.
- `src/lib/grimoire_web/live/card_live/show.ex` already exposes per-row detail with value status and catalog linkage.
- `src/lib/grimoire_web/router.ex` already keeps catalog and collection LiveViews inside `live_session :require_authenticated_user`.
- `src/test/grimoire/collection_test.exs`, `src/test/grimoire_web/live/card_live_test.exs`, `src/test/grimoire_web/live/catalog_live_test.exs`, and controller tests already cover baseline CRUD and catalog-confirmation behavior.

## Architecture Patterns

### Recommended Project Structure
```text
src/lib/grimoire/collection/          # grouped summaries, stats, valuation rules
src/lib/grimoire/instrumentation/     # Phase 1 product-event persistence and naming
src/lib/grimoire_web/live/card_live/  # collection home, add/edit/show UX
src/lib/grimoire_web/live/catalog_live/ # concept-first browse, print confirmation, add context
src/test/grimoire/                    # domain tests
src/test/grimoire_web/live/           # LiveView tests
e2e/                                  # responsive browser/mobile journeys
```

### Pattern 1: Per-Copy Storage, Grouped-Summary Presentation
**What:** Keep one `cards` row per physical copy, but present grouped summaries for browsing and editing.
**When to use:** Every collection home/detail/API listing surface in Phase 1.
**Why:** This is already how the domain works; Phase 1 should extend it with collection totals, not replace it.

### Pattern 2: Concept-First Search, Print-First Confirmation
**What:** Search Oracle-card concepts first, then confirm a print, then navigate into the collection form with `catalog_print_id`.
**When to use:** MTG add and re-identification flows.
**Why:** This already exists and matches D-05 through D-09.

### Pattern 3: Summary Stats Are a Read Model, Not a Template Calculation
**What:** Add an explicit collection stats query or struct for total value, total copies, unique count, and unpriced counts.
**When to use:** Collection home and any selective supporting surfaces that repeat collection value.
**Why:** LiveView streams are good for rows, but summary cards should not depend on template-side accumulation.

### Pattern 4: Mobile Acquisition Context Should Be Query-State, Not a Separate Product Model
**What:** Represent `single` vs `pack` as add-flow context and pre-seeded catalog filters, not as a sealed-product subsystem.
**When to use:** Phone-first add entry points.
**Why:** The current catalog already knows sets and prints; Phase 1 does not need pack simulation or product inventory modeling.

## Major Gaps to Phase 1 Decisions

| Area | Current State | Gap to Decisions |
|------|---------------|------------------|
| Collection home | `card_live/index.ex` is a plain table with no top summary cards | D-01, D-02, D-03, D-11, D-15 are not met by the default surface yet. |
| Default ordering | Grouped cards are ordered by `updated_at` / `inserted_at` recency in `Collection.list_cards/1` | D-04 requires name/identity-first ordering by default. |
| Collection-level valuation visibility | Per-row value exists; collection total does not appear on the collection home | D-10 through D-13 require value to be a default return reason. |
| Mobile add loop | Current flows work in browser, but there is no explicit single-card vs pack entry context | D-14 through D-18 are only partially represented today. |
| Instrumentation | Only infra telemetry exists; there is no product-event storage or reporting | D-19 through D-22 are net-new work. |
| Responsive collection browse | The collection surface is still table-first | Phase 1 needs a phone-maintainable summary-plus-list experience. |

## Recommended Planning Slices

### Slice 1: Tighten the Collection Truth Loop
- Add a collection stats read model for total value, total copies, unique cards, and unpriced counts.
- Redesign the collection home into a summary-plus-list surface while keeping grouped-summary semantics.
- Change default sort to name / identity first, with secondary value-oriented sorting.
- Preserve calm valuation messaging: explicit `Need finish` vs `Unavailable`.

### Slice 2: Polish Search, Print Confirmation, and Add Flows
- Keep print detail as the safest add path.
- Allow direct add from concept detail only when the currently shown print is the one being confirmed.
- Keep `Add this print` form-first; no quick-save path.
- Treat print changes during add/edit as a restart via navigation, not an in-place mutation.

### Slice 3: Improve Mobile Maintenance and Capture Product Signals
- Add explicit entry context for `single-card add` vs `pack add`.
- Implement pack add as a lightweight set-scoped search mode, not a heavy wizard.
- Make the collection home and add flow comfortable on phone-sized viewports.
- Add a small first-party product-event layer for acquisition context, device, and value intent.

## Risks and Sequencing

- **Do collection stats before UI polish.** Otherwise summary cards and row list behavior will drift or duplicate logic.
- **Do not change grouped identity rules casually.** `finish`, `condition`, and `notes` are part of the grouping key today, so edits can merge or split rows.
- **Do not let pack add turn into sealed-product modeling.** Phase 1 only needs narrowed search scope for recent acquisition context.
- **Instrument after flow boundaries are stable.** Event names and metadata are cheap once entry points are fixed; they are churn-heavy if added too early.
- **Add mobile/browser coverage before visual polish is considered done.** Current Playwright coverage is catalog-heavy and desktop-biased.

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| MTG print identity | Name/set heuristics or silent auto-matching | Existing `catalog_print_id` flow and print-detail confirmation | Trust depends on explicit print confirmation. |
| Collection totals | Template-side accumulation from streamed rows | Context-level collection stats query/struct | Keeps summary math stable and testable. |
| Pack add | Sealed-product/booster engine | Query-state + set-scoped catalog narrowing | Meets Phase 1 intent without adding a new domain. |
| Product analytics | Third-party analytics SDK or generic event bus rewrite | Small first-party instrumentation layer | Internal-only instrumentation is the locked decision. |
| Mobile collection browse | Force the existing desktop table onto phone | Responsive summary cards plus stacked/list rows | Phase 1 requires quick maintenance on phone, not desktop shrink-wrap. |

## Common Pitfalls

- **Summary/list drift:** building summary cards and row data from separate assumptions instead of one collection read model.
- **Regrouping surprises:** forgetting that notes participate in grouped identity and changing notes can change row membership.
- **Recency-default regression:** keeping current `updated_at` ordering when product decisions require name/identity first.
- **Overbuilt pack add:** modeling products, boosters, or probabilities when a scoped search context is enough.
- **Desktop-only signoff:** relying on existing LiveView and desktop E2E coverage without a phone-focused collection flow test.

## Validation Architecture

### Existing Coverage
- `src/test/grimoire/collection_test.exs` covers grouped CRUD, MTG print enforcement, and quantity/finish/condition handling.
- `src/test/grimoire_web/live/card_live_test.exs` covers manual collection CRUD.
- `src/test/grimoire_web/live/catalog_live_test.exs` covers concept-first catalog browse, print detail, and add-from-print behavior.
- `src/test/grimoire_web/controllers/card_controller_test.exs` and `catalog_controller_test.exs` cover the versioned API.
- `e2e/catalog.spec.js` covers catalog browse/detail behavior in a browser.

### Gaps the Planner Should Budget
- Collection-home summary cards and total-value behavior do not have dedicated tests.
- Default name/identity ordering does not have dedicated coverage.
- There is no phone-specific collection maintenance E2E test.
- There is no instrumentation test surface yet.
- There is no explicit pack-add test path yet.

### Recommended Commands
- Quick domain/UI loop:
```bash
mix test src/test/grimoire/collection_test.exs \
  src/test/grimoire_web/live/card_live_test.exs \
  src/test/grimoire_web/live/catalog_live_test.exs -x
```
- Full Phase 1 validation:
```bash
mix precommit
pnpm test:e2e:local
```

## Sources

- `.planning/phases/01-collection-tracking-mvp/01-CONTEXT.md`
- `.planning/REQUIREMENTS.md`
- `.planning/STATE.md`
- `AGENTS.md`
- `mix.exs`
- `docs/architecture.md`
- `src/lib/grimoire/application.ex`
- `src/lib/grimoire/collection.ex`
- `src/lib/grimoire/collection/card.ex`
- `src/lib/grimoire/collection/card_summary.ex`
- `src/lib/grimoire/collection/valuation.ex`
- `src/lib/grimoire_web/router.ex`
- `src/lib/grimoire_web/live/card_live/index.ex`
- `src/lib/grimoire_web/live/card_live/form.ex`
- `src/lib/grimoire_web/live/card_live/show.ex`
- `src/lib/grimoire_web/live/catalog_live/index.ex`
- `src/lib/grimoire_web/live/catalog_live/show.ex`
- `src/lib/grimoire_web/components/core_components.ex`
- `src/test/grimoire/collection_test.exs`
- `src/test/grimoire_web/live/card_live_test.exs`
- `src/test/grimoire_web/live/catalog_live_test.exs`
- `src/test/grimoire_web/controllers/card_controller_test.exs`
- `src/test/grimoire_web/controllers/catalog_controller_test.exs`
- `e2e/catalog.spec.js`
- `playwright.config.js`

## Metadata

**Confidence breakdown:**
- Brownfield capabilities: HIGH - directly inspected in repo code and tests
- Major gaps to Phase 1 decisions: HIGH - directly compared against locked decisions
- Recommended slices: MEDIUM - derived from repo shape plus roadmap structure
- Risks and sequencing: MEDIUM - product/UX planning judgment on top of current code

**Research date:** 2026-03-31
**Valid until:** 2026-04-30
