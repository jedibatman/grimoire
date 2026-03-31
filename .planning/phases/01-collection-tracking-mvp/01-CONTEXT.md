# Phase 1: Collection Tracking MVP - Context

**Gathered:** 2026-03-31
**Status:** Ready for planning

<domain>
## Phase Boundary

Phase 1 delivers a trusted MTG collection workflow that lets a user keep an
accurate record of what they own, identify the right print, and understand what
their collection is worth right now. It includes responsive mobile web support
and internal product instrumentation, but it does not include premium
analytics, camera recognition, deck workflows, or simulation work.

</domain>

<decisions>
## Implementation Decisions

### Collection default experience
- **D-01:** The default collection surface should be a hybrid summary-plus-list
  experience rather than a pure dense table or a gallery-first layout.
- **D-02:** The top summary area should show collection value, total copy count,
  and unique-card count by default.
- **D-03:** Collection rows should balance card identity and estimated value in
  the same row, instead of making either one overwhelmingly dominant.
- **D-04:** The default collection ordering should be name / identity first,
  with value-oriented sorting available as a secondary behavior rather than the
  default.

### Add-card and print confirmation flow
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

### Value visibility in the free product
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

### Mobile maintenance loop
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

### Instrumentation and success signals
- **D-19:** The clearest Phase 1 success signal is repeat maintenance after new
  acquisitions.
- **D-20:** The strongest supporting signal is revisiting value surfaces tied to
  owned cards rather than generic catalog browsing.
- **D-21:** Instrumentation should be internal-only in Phase 1; it should not
  show activity mechanics or streak-style feedback to users.
- **D-22:** The minimum useful segmentation is acquisition context, device, and
  value intent, but the event model should stay simple enough that it does not
  become its own project.

### the agent's Discretion
- Exact visual treatment of summary cards, row density, and responsive
  typography
- The precise set of secondary collection-level surfaces that repeat total
  value
- Event naming conventions and storage shape, provided they preserve the chosen
  signal dimensions

</decisions>

<canonical_refs>
## Canonical References

**Downstream agents MUST read these before planning or implementing.**

### Product scope and core value
- `.planning/PROJECT.md` — Product framing, core value, active requirements, and
  out-of-scope guardrails
- `.planning/REQUIREMENTS.md` — Checkable requirement set for Phase 1 and later
  phases
- `.planning/ROADMAP.md` — Canonical phase definitions, dependencies, and
  success criteria
- `.planning/STATE.md` — Current project position and active concerns

### Phase-1 product framing
- `.planning/phases/PHASE-1-DISCUSSION.md` — Earlier Phase 1 discussion about
  collection truth, current value, responsive mobile web, and instrumentation
- `.planning/research/PROJECT-BRIEF.md` — Original product concept and planning
  goal
- `.planning/research/PRODUCT.md` — Product thesis, MVP boundary, and sequencing
  rationale
- `.planning/research/BUSINESS.md` — Freemium and paid-analytics monetization
  direction that constrains Phase 1 packaging

### Existing implementation context
- `.planning/codebase/ARCHITECTURE.md` — Current domain boundaries and request
  topology
- `.planning/codebase/STACK.md` — Current stack and delivery topology
- `.planning/codebase-map/QUALITY.md` — Quality patterns and current repo
  expectations
- `.planning/codebase-map/CONCERNS.md` — Existing product and technical concerns
  worth preserving during planning

</canonical_refs>

<code_context>
## Existing Code Insights

### Reusable Assets
- `src/lib/grimoire_web/live/card_live/index.ex`: Existing collection index
  table and value formatting can be evolved into the hybrid summary-plus-list
  experience.
- `src/lib/grimoire_web/live/card_live/form.ex`: Existing add/edit flow already
  supports finish, condition, quantity, and catalog-backed print selection.
- `src/lib/grimoire_web/live/catalog_live/show.ex`: Existing concept-detail and
  print-detail surfaces already support concept-first browsing and print-level
  confirmation.
- `src/lib/grimoire/collection.ex` and `src/lib/grimoire/collection/valuation.ex`:
  Existing grouped-summary and valuation logic provide a strong base for Phase 1.

### Established Patterns
- Collection persistence is per-copy, but browser/API collection surfaces are
  grouped summaries.
- MTG catalog browsing is concept-first, with print-specific detail and
  add-to-collection integration already present.
- Locale-aware formatting and normalized print prices already exist, so Phase 1
  planning can focus on experience and instrumentation rather than raw pricing
  plumbing.
- Authenticated user flows are LiveView-first and already live inside the
  authenticated browser session boundary.

### Integration Points
- Collection home and grouped summary presentation: `src/lib/grimoire_web/live/card_live/index.ex`
- Collection add/edit flow: `src/lib/grimoire_web/live/card_live/form.ex`
- Owned-card detail surface: `src/lib/grimoire_web/live/card_live/show.ex`
- MTG concept and print confirmation surfaces: `src/lib/grimoire_web/live/catalog_live/show.ex`
- Domain-level collection operations and valuation: `src/lib/grimoire/collection.ex`

</code_context>

<specifics>
## Specific Ideas

- The collection page should feel summary-first but still allow serious
  inventory scanning.
- The concept page may expose a direct add action when the currently displayed
  print is already the intended one.
- Mobile add should explicitly distinguish single-card acquisition from
  pack-based acquisition, with pack mode narrowing search scope.
- Value should feel important in the free experience, but it should still read
  as “worth now” rather than as a premium analytics dashboard.

</specifics>

<deferred>
## Deferred Ideas

None — discussion stayed within phase scope.

</deferred>

---

*Phase: 01-collection-tracking-mvp*
*Context gathered: 2026-03-31*
