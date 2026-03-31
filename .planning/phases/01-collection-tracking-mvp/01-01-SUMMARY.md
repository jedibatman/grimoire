---
phase: 01-collection-tracking-mvp
plan: 01
subsystem: ui
tags: [phoenix-liveview, ecto, collection, valuation]
requires: []
provides:
  - grouped collection stats read model for total value and valuation gaps
  - name-first grouped collection ordering with optional highest-value sorting
  - summary-first collection home with grouped row actions
affects: [01-02-plan, 01-03-plan, collection-home, mobile-browse]
tech-stack:
  added: []
  patterns: [grouped summary read model, URL-driven LiveView sorting]
key-files:
  created: [src/lib/grimoire/collection/stats.ex]
  modified:
    [
      src/lib/grimoire/collection.ex,
      src/lib/grimoire_web/live/card_live/index.ex,
      src/test/grimoire/collection_test.exs,
      src/test/grimoire_web/live/card_live_test.exs
    ]
key-decisions:
  - "Aggregate collection metrics in a dedicated Collection.Stats struct built from grouped summaries instead of template-side accumulation."
  - "Drive collection sorting through the LiveView URL state so name-first and highest-value views stay deterministic and testable."
patterns-established:
  - "Collection totals and grouped rows share the same grouped-summary query source."
  - "Collection home sorting toggles patch the current LiveView instead of rebuilding row state client-side."
requirements-completed: [COL-02, COL-03, COL-04, VAL-02, VAL-03]
duration: 8min
completed: 2026-03-31
---

# Phase 01 Plan 01: Tighten the Core Collection Truth Loop Summary

**Grouped collection stats with value-aware summaries and a summary-first LiveView collection home**

## Performance

- **Duration:** 8 min
- **Started:** 2026-03-31T14:40:48-05:00
- **Completed:** 2026-03-31T19:48:33Z
- **Tasks:** 2
- **Files modified:** 5

## Accomplishments

- Added `Grimoire.Collection.Stats` plus `Collection.collection_stats/1` so total value, copy counts, unique groups, and valuation gaps come from the grouped collection truth source.
- Replaced recency-first grouped ordering with name-and-identity ordering by default and added opt-in highest-value sorting for grouped summaries.
- Rebuilt `/cards` into a summary-first collection home with three top metrics, grouped card rows, explicit edit/delete actions, and calm missing-value messaging.

## Task Commits

Each task was committed atomically:

1. **Task 1: Add a collection stats read model and deterministic grouped ordering**
   - `6126e7f` (test)
   - `8a9f307` (feat)
   - `d46ec3c` (refactor)
2. **Task 2: Rebuild the collection home as the summary-plus-list default**
   - `a508367` (test)
   - `eea0ad7` (feat)

**Plan metadata:** Pending final docs commit at summary creation time.

## Files Created/Modified

- `src/lib/grimoire/collection/stats.ex` - Collection stats struct for summary metrics and valuation-gap counts.
- `src/lib/grimoire/collection.ex` - Shared grouped query ordering, highest-value sorting, and stats aggregation.
- `src/lib/grimoire_web/live/card_live/index.ex` - Summary-first collection home with URL-driven sort state and grouped row layout.
- `src/test/grimoire/collection_test.exs` - Domain coverage for grouped ordering, value sorting, and stats rollups.
- `src/test/grimoire_web/live/card_live_test.exs` - LiveView coverage for summary cards, calm missing-value copy, and sort behavior.

## Decisions Made

- Used the collection context, not the LiveView, as the source of truth for summary metrics so grouped rows and totals cannot drift.
- Kept the alternate sort as a URL-patched LiveView state rather than an in-memory-only toggle so refreshes and tests remain deterministic.

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 3 - Blocking] Replaced invalid `mix test ... -x` verification commands during execution**
- **Found during:** Task 1 and Task 2 verification
- **Issue:** The plan’s `-x` flag is not supported by this Mix version, so the prescribed verification commands failed before running tests.
- **Fix:** Ran the same targeted `mix test` commands without `-x` and continued execution with the valid command form.
- **Files modified:** None
- **Verification:** `mix test src/test/grimoire/collection_test.exs`, `mix test src/test/grimoire_web/live/card_live_test.exs`, `mix test src/test/grimoire/collection_test.exs src/test/grimoire_web/live/card_live_test.exs src/test/grimoire_web/controllers/card_controller_test.exs`, and `mix precommit`
- **Committed in:** Not applicable

---

**Total deviations:** 1 auto-fixed (1 blocking)
**Impact on plan:** No scope change. The deviation only corrected the execution command shape so verification could run.

## Issues Encountered

- `mix precommit` reformatted one reducer line in `src/lib/grimoire/collection.ex`, so that formatter-only change was committed separately as `d46ec3c` to keep the worktree clean before docs/state updates.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- The collection home now exposes stable grouped stats and sort behavior that Phase `01-02` can reuse while polishing the print-confirmation and add flows.
- Mobile-focused work in `01-03` can build on the summary-first row layout instead of adapting the old table.

## Self-Check

PASSED

- FOUND: `.planning/phases/01-collection-tracking-mvp/01-01-SUMMARY.md`
- FOUND: `6126e7f`
- FOUND: `8a9f307`
- FOUND: `a508367`
- FOUND: `eea0ad7`
- FOUND: `d46ec3c`

---
*Phase: 01-collection-tracking-mvp*
*Completed: 2026-03-31*
