---
phase: 01
slug: collection-tracking-mvp
status: draft
nyquist_compliant: true
wave_0_complete: true
created: 2026-03-31
---

# Phase 01 — Validation Strategy

> Per-phase validation contract for feedback sampling during execution.

---

## Test Infrastructure

| Property | Value |
|----------|-------|
| **Framework** | ExUnit with Phoenix.LiveViewTest plus Playwright for responsive browser flows |
| **Config file** | `mix.exs`, `playwright.config.js` |
| **Quick run command** | `Run the current task's <automated> command from the map below` |
| **Full suite command** | `mix precommit && docker compose --profile e2e run --rm e2e` |
| **Estimated runtime** | ~300 seconds |

---

## Sampling Rate

- **After every task commit:** Run the current task's `<automated>` command from the map below
- **After every plan wave:** Run `mix precommit && docker compose --profile e2e run --rm e2e`
- **Before `$gsd-verify-work`:** Full suite must be green
- **Max feedback latency:** 300 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Test Type | Automated Command | File Exists | Status |
|---------|------|------|-------------|-----------|-------------------|-------------|--------|
| 01-01-01 | 01-01 | 1 | COL-04, VAL-02, VAL-03 | unit | `mix test src/test/grimoire/collection_test.exs -x` | `src/test/grimoire/collection_test.exs` ✅ | ⬜ pending |
| 01-01-02 | 01-01 | 1 | COL-02, COL-03, COL-04, VAL-02, VAL-03 | LiveView | `mix test src/test/grimoire_web/live/card_live_test.exs -x` | `src/test/grimoire_web/live/card_live_test.exs` ✅ | ⬜ pending |
| 01-02-01 | 01-02 | 1 | CAT-01, CAT-02, CAT-03, VAL-01 | LiveView + browser | `mix test src/test/grimoire_web/live/catalog_live_test.exs -x && pnpm exec playwright test e2e/catalog.spec.js` | `src/test/grimoire_web/live/catalog_live_test.exs` ✅, `e2e/catalog.spec.js` ✅ | ⬜ pending |
| 01-02-02 | 01-02 | 1 | COL-01, CAT-02 | LiveView | `mix test src/test/grimoire_web/live/card_print_selection_test.exs src/test/grimoire_web/live/catalog_live_test.exs -x` | `src/test/grimoire_web/live/card_print_selection_test.exs` created in `01-02-02` | ⬜ pending |
| 01-03-01 | 01-03 | 2 | MOB-01, MOB-02 | LiveView + browser | `mix test src/test/grimoire_web/live/card_mobile_flow_test.exs -x && pnpm exec playwright test e2e/collection_mobile.spec.js` | `src/test/grimoire_web/live/card_mobile_flow_test.exs` and `e2e/collection_mobile.spec.js` created in `01-03-01` | ⬜ pending |
| 01-03-02 | 01-03 | 2 | OBS-01 | unit + LiveView | `mix test src/test/grimoire/instrumentation/product_events_test.exs src/test/grimoire_web/live/card_mobile_flow_test.exs -x` | `src/test/grimoire/instrumentation/product_events_test.exs` created in `01-03-02`; `src/test/grimoire_web/live/card_mobile_flow_test.exs` reused from `01-03-01` | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

No standalone Wave 0 plan is required. New test files are created by their owning tasks (`01-02-02`, `01-03-01`, and `01-03-02`) as task-local TDD, and the execution agent should run each task's own `<automated>` command after the file lands.

---

## Manual-Only Verifications

| Behavior | Requirement | Why Manual | Test Instructions |
|----------|-------------|------------|-------------------|
| Summary cards stay readable and tappable on a phone-width collection home | MOB-01, MOB-02 | Visual density, gesture comfort, and tap-target spacing are not fully captured by ExUnit assertions | Open the collection home at a 390x844 viewport, confirm the cards stack with `Collection value` first, and confirm primary add and row-detail actions remain comfortably tappable without horizontal scrolling. |
| `Single-card add` and `Pack add` feel like explicit contexts instead of a wizard | MOB-01, MOB-02 | The distinction between lightweight scoped search and a heavy multi-step flow is an interaction judgment, not a binary DOM check | On a phone viewport, enter the add flow from each context, confirm the active context label is visible, confirm pack mode narrows the search scope, and confirm the flow still reaches the standard collection form before save. |

---

## Validation Sign-Off

- [x] All tasks have `<automated>` verify or Wave 0 dependencies
- [x] Sampling continuity: no 3 consecutive tasks without automated verify
- [x] No standalone Wave 0 prerequisites remain; new test files are created inside their owning tasks
- [x] No watch-mode flags
- [x] Feedback latency < 300s
- [x] `nyquist_compliant: true` set in frontmatter

**Approval:** approved 2026-03-31
