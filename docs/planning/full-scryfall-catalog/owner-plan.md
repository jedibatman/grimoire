# Full Scryfall Catalog Seed And Refresh

Status: complete
Owner: Codex
Last updated: 2026-06-01

## Summary

Replace the current Standard-family-curated MTG catalog baseline with a full local
Scryfall `default_cards` baseline so Commander deck building and simulation can
resolve Commander-only, supplemental, and older cards. The same full-catalog
selection must apply to the committed default seed, local snapshot imports,
scheduled snapshot refresh jobs, browser admin controls, API admin imports, and
pricing refresh matching.

The user explicitly approved execution in the same request. This plan remains
the source of truth for implementation status, validation evidence, and review
closeout.

## Intent And Confidence Check

- Explicit ask: update the existing default seed so the entire Scryfall database
  is included rather than the curated Standard-card set, and ensure catalog
  refresh can refresh the card database over time for Commander deck building.
- Inferred goal: make Commander deck construction depend on a real local catalog
  instead of a partial seed that blocks Commander-only cards.
- Explicit constraints and excluded intent: use `create-execution-plan` and
  `execute-execution-plan`; use subagents for design, implementation, testing,
  and peer review; keep the app's Scryfall-first provider posture.
- Ambiguous areas and rework risk: "entire Scryfall DB" could mean Scryfall
  `all_cards`, but current repo contracts all use `default_cards`; importing
  every language from `all_cards` would change storage, search, duplicate-card,
  and UI semantics.
- Repo-evidenced facts: `Catalog.SeedBuilder` currently writes
  `selection: all_prints_for_standard_family_oracle_cards`; `Catalog.sync_mtg/1`
  uses `source_kind: "snapshot"` and `Dataset.selection_candidate?/3` filters
  snapshots to Standard-family Oracle IDs; admin, CLI, API, and Oban flows all
  enqueue that same snapshot path.
- Intent confidence: high for full `default_cards`; medium for excluding
  Scryfall `all_cards`.
- Approval to implement: yes.
- Revision triggers: user explicitly asks for `all_cards`; import performance
  becomes unacceptable in local validation; seed artifact is too large for repo
  policy; Scryfall bulk metadata shape changes.

## Discovery Summary

- Sources inspected:
  - `README.md`
  - `docs/architecture.md`
  - `docs/catalog-source-roadmap.md`
  - `src/lib/grimoire/catalog.ex`
  - `src/lib/grimoire/catalog/dataset.ex`
  - `src/lib/grimoire/catalog/seed_builder.ex`
  - `src/lib/grimoire/catalog/scryfall.ex`
  - `src/lib/grimoire/catalog/refresh_signals.ex`
  - `src/lib/grimoire/operations.ex`
  - `src/lib/grimoire/operations/workers/catalog_refresh_worker.ex`
  - `src/lib/mix/tasks/catalog.bootstrap.ex`
  - `src/lib/mix/tasks/catalog.sync.ex`
  - `src/lib/mix/tasks/catalog.seed.refresh.ex`
  - `src/lib/grimoire_web/controllers/admin/catalog_import_controller.ex`
  - `src/test/grimoire/catalog_test.exs`
  - `src/test/grimoire/operations_test.exs`
  - `src/test/grimoire/catalog_refresh_signals_test.exs`
  - `src/test/support/fixtures/catalog_fixtures.ex`
  - `src/test/support/fixtures/files/default_cards_fixture.json`
  - `src/priv/catalog/mtg/default_cards_seed_manifest.json`
- Runtime/ownership path:
  - `mix setup` -> `catalog.bootstrap mtg` -> `Catalog.bootstrap_mtg/1` ->
    committed seed files.
  - `mix catalog.seed.refresh mtg` -> `Catalog.refresh_mtg_seed/1` ->
    `SeedBuilder.refresh_mtg_seed/1` -> committed seed files.
  - `mix catalog.sync mtg`, admin UI, and admin API -> `Operations` ->
    `CatalogRefreshWorker` -> `Catalog.import_mtg(:snapshot, opts)` ->
    `Catalog.sync_mtg/1`.
  - `Catalog.sync_mtg/1` -> `import_dataset/3` ->
    `Dataset.selection_candidate?/3`.
- Current behavior:
  - Seed generation uses `Dataset.selected_oracle_ids(source_path, :snapshot,
    resolved_sets)`, so the committed seed includes all prints only for Oracle
    cards with at least one Standard-family print.
  - Snapshot refresh also filters to Standard-family Oracle IDs because
    `source_kind: "snapshot"` maps to the Standard-family selection predicate.
  - Pricing refresh only updates existing imported prints, so it cannot cover
    Commander-only cards until the broader import includes them.
- Constraints and test surfaces:
  - Continue using Scryfall `default_cards`, `/sets`, and `/symbology`.
  - Keep `standard_family_print_count` and Standard-family featured-print
    preference as useful ranking/display metadata, but no longer use it as an
    inclusion gate.
  - Preserve local-file fixture testing, Bypass-backed metadata tests, Oban job
    tests, admin API queue tests, and docs.
- Unresolved unknowns:
  - Whether the regenerated full seed artifact remains practical for the repo
    depends on generation runtime and final compressed size.
  - None blocking after plan review incorporation. Commander readiness will get
    an explicit full-catalog coverage marker in this slice.

## Scope

- In scope:
  - Full `default_cards` inclusion for seed generation and snapshot imports.
  - Persist import `selection` metadata so old curated imports do not satisfy
    Commander full-catalog readiness.
  - Preserve set import, Standard-family flags, print grouping, featured print
    preference, and pricing refresh behavior.
  - Broaden smart-signal `/sets` delta wording and detection from
    Standard-family-only released set metadata to released set metadata so
    supplemental Commander releases can trigger the same snapshot-refresh seam.
  - Update tests and fixtures so non-Standard Commander/supplemental cards are
    imported by seed and snapshot flows.
  - Update Commander readiness logic/copy so full seed imports can satisfy
    catalog readiness and old curated imports cannot.
  - Update README/architecture copy and committed seed metadata.
  - Regenerate the committed full seed artifact. If this is not practical, stop
    for explicit user approval instead of changing scope.
  - Record design review, implementation review, and validation evidence.
- Out of scope:
  - Switching to Scryfall `all_cards`.
  - Importing rulings, tagger data, images, or MTGJSON.
  - Adding new Commander simulation behavior.
  - Changing REST API routes or admin authorization.
  - Deploying, pushing, or opening a PR unless separately requested.
- Public/interface changes:
  - CLI/admin/API operation names remain the same.
  - Import counts and freshness summaries now represent full `default_cards`
    snapshot imports.
  - Seed manifest `selection` changes to a full-catalog value.
  - `catalog_imports.selection` is added as audit/provenance metadata.
- Assumptions/defaults:
  - A1: "Entire Scryfall DB" means full `default_cards`, not `all_cards`.
  - A2: The committed seed may be large but remains acceptable if it is the same
    dataset already required for local Commander readiness.
  - A3: Full-catalog import should keep `source_kind` values `seed` and
    `snapshot` for compatibility, with `selection` as the new coverage marker.
  - A4: Weekly full refresh plus daily smart-signal evaluation is sufficient for
    now; no cadence change is required in this slice.

## Decision Log

| Date | Decision | Source | Alternatives Considered | Confidence | Impact |
| --- | --- | --- | --- | --- | --- |
| 2026-06-01 | Use full Scryfall `default_cards` as the local full-catalog baseline. | User ask plus existing catalog contracts. | `all_cards`; `oracle_cards`; keep curated seed and rely on snapshot. | Medium | Avoids language duplicate semantics while covering Commander deck construction. |
| 2026-06-01 | Remove Standard-family inclusion filtering from both seed and snapshot imports, but keep Standard-family metadata for ranking/display. | `Catalog.Dataset`, `Catalog`, UI/API fields. | Add a new source kind; fork importer paths. | High | One selection rule covers CLI, Oban, admin UI, and API. |
| 2026-06-01 | Add `catalog_imports.selection` and use it for Commander full-catalog readiness rather than generic browsing readiness. | Broad plan review and current `Catalog.catalog_ready?/0` usage. | Infer from source kind; require snapshot only; keep readiness generic. | High | Old curated imports stay browse-ready but not Commander-ready. |
| 2026-06-01 | Keep scheduled refresh cadence and broaden smart-signal set deltas to released sets, while retaining bulk metadata as the primary card-database freshness signal. | Discovery subagents and `RefreshSignals`. | Daily full refresh; remove set deltas entirely; keep Standard-family deltas. | Medium | Existing weekly refresh and admin controls continue to refresh the full catalog, and supplemental releases are no longer ignored by set-delta signals. |

## Assumption Ledger

| ID | Assumption | Basis | Confidence | If Wrong | Reversibility | Needs User Approval? | Retirement Trigger | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A1 | Full catalog means Scryfall `default_cards`, not `all_cards`. | README says `default_cards` is the only imported dataset; current Scryfall metadata on 2026-06-01 has `default_cards` around 539 MB and `all_cards` around 2.51 GB. | Medium | Need a larger dataset switch with language/duplicate semantics. | Medium | No, defaulted for execution. | User requests `all_cards` or Commander validation needs non-default language-only data. | active |
| A2 | Committing the regenerated full seed is acceptable if generation completes and size remains practical. | The existing seed is already committed and the user asked to update the default seed. | Medium | Need to keep seed uncommitted and require snapshot bootstrap. | Medium | No, defaulted for execution. | Regenerated artifact is too large or validation cannot complete. | active |
| A3 | Existing source kinds remain compatible, and `catalog_imports.selection` records full-catalog coverage. | Broad plan review found source kind alone cannot distinguish old curated imports from new full imports. | High | Add more coverage metadata later. | High | No | Tests or review show selection is insufficient. | active |
| A4 | Weekly full refresh plus daily smart-signal evaluation is sufficient for now. | Existing operations design and user ask for refresh capability, not a new cadence. | Medium | Need a cadence/config change later. | High | No | User requests daily full refresh or stale Commander data becomes a real issue. | active |

## Open Questions

| Question | Why It Matters | Blocking? | Owner | Status |
| --- | --- | --- | --- | --- |
| Should this switch use `all_cards` instead of `default_cards`? | Would materially change data size and card-language semantics. | No | User | Defaulted to `default_cards` under A1. |
| Should the full seed artifact be committed after regeneration? | Affects repository size and clone/setup ergonomics. | No | Codex | Required by this plan; if impractical, stop for explicit user approval. |

## Approval And Readiness Gates

| Gate | Required Before | Status | Approval Source | Blocking Conditions | Evidence |
| --- | --- | --- | --- | --- | --- |
| Plan approval | Any code edits | approved | User asked to create and execute this plan on 2026-06-01. | None. | This plan. |
| Material assumption approval | Tasks depending on A1/A2/A3 | approved by default | Repo evidence and user execution request. | User contradicts an assumption. | Assumption ledger. |
| Implementation start | First executable task | approved | User asked to execute the plan; final broad plan rereview reported no material findings. | None. | Review ledger. |
| Deploy/staging | Push or deploy | pending | Not requested. | User requests deploy/push. | None. |

## Checkpoint / Commit / Deploy Policy

- Commit policy: do not commit unless the user asks after implementation, or
  unless a later instruction changes this. Keep the working tree ready to commit.
- Push/PR policy: no push or PR without explicit user request.
- Staging/deploy policy: no staging or production deployment in this slice.
- Rollback or recovery notes: code changes can be reverted independently from
  regenerated seed artifacts; if the full seed is too large, pause and ask the
  user before changing the committed-seed requirement.

## Plan Tree

- Milestone M1: Full-catalog selection semantics.
  - Slice M1.S1: Seed and snapshot import selection.
    - Task M1.S1.T1: Add import selection provenance and readiness contract.
    - Task M1.S1.T2: Change dataset selection helpers and seed builder metadata.
    - Task M1.S1.T3: Update catalog tests and fixtures for Commander-only cards.
- Milestone M2: Operator-facing refresh readiness.
  - Slice M2.S1: Refresh jobs and docs.
    - Task M2.S1.T1: Verify Oban/CLI/API/admin paths continue to refresh full
      `default_cards`.
    - Task M2.S1.T2: Update README and architecture docs.
- Milestone M3: Seed artifact and closeout.
  - Slice M3.S1: Regenerate/validate seed and run gates.
    - Task M3.S1.T1: Refresh or validate committed seed files.
    - Task M3.S1.T2: Run final validation and implementation peer review.

## Dependency And Concurrency Map

| Unit | Depends On | Can Run In Parallel With | Write Scope | Blocking Notes |
| --- | --- | --- | --- | --- |
| M1.S1.T1 | Plan review closeout | None | migration, `Catalog.Import`, `Catalog`, `Decks`, Commander readiness tests | Shared schema/readiness contract; keep local owner. |
| M1.S1.T2 | M1.S1.T1 | None | `src/lib/grimoire/catalog/dataset.ex`, `src/lib/grimoire/catalog/seed_builder.ex` | Shared import semantics; keep local owner. |
| M1.S1.T3 | M1.S1.T2 | M2.S1.T2 after selection terms settle | `src/test/grimoire/catalog_test.exs`, fixtures, SeedBuilder tests | Tests assert new selection. |
| M2.S1.T1 | M1.S1.T2 | M2.S1.T2 | Operations/API/admin signal tests and copy | Includes admin LiveView signal labels/copy. |
| M2.S1.T2 | M1.S1.T2 | M1.S1.T3 | `README.md`, `docs/architecture.md` | Can be delegated after terms settle. |
| M3.S1.T1 | M1/M2 code settled | None | `src/priv/catalog/mtg/*seed*` | Large generated artifact; one owner only. |
| M3.S1.T2 | All tasks | None | Plan ledger only | Requires tests and peer review. |

## Milestones

### Milestone M1: Full-Catalog Selection Semantics

Goal: make seed and snapshot imports include every valid Scryfall `default_cards`
payload instead of using Standard-family membership as an inclusion gate.

Exit criteria:
- `Dataset.selection_candidate?/3` or equivalent import logic includes all valid
  `default_cards` payloads for `seed` and `snapshot`.
- Completed full-catalog imports persist `selection: "full_default_cards"` and
  old or missing selections do not satisfy Commander readiness.
- `standard_family_print_count` remains accurate metadata.
- Seed manifest selection says full `default_cards`.

#### Slice M1.S1: Seed And Snapshot Import Selection

Goal: change the shared selection logic and prove Commander/supplement-only cards
import through both seed and snapshot flows.
Dependencies: plan review.
Implementation notes: prefer a small helper rename or doc update over a new
source kind; preserve existing public source values.
Validation: focused catalog tests.
Peer review gate: slice-level.
Status: complete.

##### Task M1.S1.T1: Add Import Selection Provenance And Readiness Contract

Status: complete
Write scope: catalog import schema/readiness and Commander validation boundary.
Expected files/surfaces:
- `src/priv/repo/migrations/*_add_catalog_import_selection.exs`
- `src/lib/grimoire/catalog/import.ex`
- `src/lib/grimoire/catalog.ex`
- `src/lib/grimoire/decks.ex`
- `src/lib/grimoire/decks/commander_validation_report.ex`
- `src/lib/grimoire_web/live/deck_live/show.ex`
- `src/test/grimoire/decks_test.exs`
- `src/test/grimoire_web/live/deck_live_test.exs`
Depends on assumption IDs/open questions: A1, A3.
Required approval gates: plan rereview closeout, implementation start.
Dependencies: broad plan rereview closeout.
Steps:
- Add nullable `selection` metadata to `catalog_imports`.
- Persist `full_default_cards` for new seed and snapshot imports.
- Keep generic `Catalog.catalog_ready?/0` for browsing, and add a
  Commander/full-catalog readiness function that requires a completed import
  with `selection: "full_default_cards"`.
- Pass the full-catalog readiness result into Commander validation.
- Update readiness copy so seed-only is not inherently insufficient once the
  seed is full, while partial or old curated imports remain insufficient.
Validation required:
- `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs`
Implementation review gate: slice-level implementation subagent review plus
testing/validation subagent review before completion.
Completion evidence: 2026-06-01 focused validation passed with 38 tests, 0 failures; after review fixes, combined Commander/operations validation passed with 71 tests, 0 failures; final `mix precommit` passed with 482 tests, 0 failures.
Review notes: implementation review found seed-manifest and legacy-snapshot selection bugs; targeted rereview reported no material findings remain.
Ledger: Added `catalog_imports.selection`, `Catalog.mtg_commander_catalog_ready?/0`, full-catalog readiness boundary in `Decks.validate_commander_deck/2`, and updated Commander readiness copy/tests. Review fixes now derive seed selection from the manifest and require full selection before snapshot imports can skip.

##### Task M1.S1.T2: Change Selection Helpers

Status: complete
Write scope: catalog selection and seed builder code.
Expected files/surfaces:
- `src/lib/grimoire/catalog/dataset.ex`
- `src/lib/grimoire/catalog/seed_builder.ex`
Depends on assumption IDs/open questions: A1, A3.
Required approval gates: plan review closeout, implementation start.
Dependencies: M1.S1.T1.
Steps:
- Make `seed` and `snapshot` selection include every payload with required
  Scryfall identity fields.
- Keep `standard_family_print?/2` unchanged for display/ranking counters.
- Update seed result and manifest selection naming to the exact
  `full_default_cards` token used by import readiness.
Validation required:
- `mix test src/test/grimoire/catalog_test.exs`
Implementation review gate: slice-level implementation subagent review plus
testing/validation subagent review before completion.
Completion evidence: 2026-06-01 `mix test src/test/grimoire/catalog_test.exs` passed with 22 tests, 0 failures.
Review notes: covered by M1 slice implementation review.
Ledger: Changed seed/snapshot selection to all valid `default_cards` rows; seed manifest token is `full_default_cards`.

##### Task M1.S1.T3: Update Catalog Fixtures, SeedBuilder Tests, And Assertions

Status: complete
Write scope: catalog tests and fixture files.
Expected files/surfaces:
- `src/test/grimoire/catalog_test.exs`
- `src/test/grimoire/catalog/seed_builder_test.exs` or equivalent focused test
- `src/test/support/fixtures/files/default_cards_fixture.json`
- `src/test/support/fixtures/files/default_cards_seed_manifest.json`
Depends on assumption IDs/open questions: A1.
Required approval gates: plan review closeout, implementation start.
Dependencies: M1.S1.T2.
Steps:
- Add a Commander/supplement-only fixture print whose Oracle ID has no
  Standard-family print.
- Update snapshot and seed bootstrap assertions to include that Oracle card.
- Replace the old "Standard-family selection" test with a "full default_cards
  import preserves Standard-family counters" test.
- Add a direct seed-refresh test that inspects generated manifest selection,
  counts, gzip contents, and inclusion of the supplemental-only Oracle ID.
- Add stale-row deletion and pricing-refresh regressions sized to the fixture.
Validation required:
- `mix test src/test/grimoire/catalog_test.exs`
Implementation review gate: slice-level implementation subagent review plus
testing/validation subagent review before completion.
Completion evidence: 2026-06-01 `mix test src/test/grimoire/catalog_test.exs` passed with 22 tests, 0 failures.
Review notes: covered by M1 slice implementation review.
Ledger: Added supplemental-only `Command Tower` fixture, direct seed-refresh assertions, stale-row deletion regression, and updated fixture counts.

### Milestone M2: Operator-Facing Refresh Readiness

Goal: verify the existing refresh seams refresh the full local card database and
make docs match the new baseline.

Exit criteria:
- CLI, Oban worker, admin API, and admin UI copy remain accurate.
- Smart-signal refresh still queues snapshot work when Scryfall `default_cards`
  metadata or released set metadata changes.
- README and architecture no longer claim Standard-family-curated inclusion.

#### Slice M2.S1: Refresh Jobs And Docs

Goal: align operator-facing refresh behavior and documentation with full
`default_cards` imports.
Dependencies: M1.S1.
Implementation notes: code changes should be minimal unless tests expose a real
refresh gap.
Validation: operations/admin/API tests and docs checks.
Peer review gate: slice-level.
Status: complete.

##### Task M2.S1.T1: Verify Refresh Seams

Status: complete
Write scope: operations tests and refresh copy only if needed.
Expected files/surfaces:
- `src/test/grimoire/operations_test.exs`
- `src/test/grimoire/catalog_refresh_signals_test.exs`
- `src/test/grimoire_web/controllers/admin/catalog_import_controller_test.exs`
- `src/test/grimoire_web/live/admin_live_test.exs`
- `src/lib/grimoire_web/live/admin_live/index.ex`
- `src/lib/grimoire/catalog/refresh_signals.ex` if wording changes are needed.
Depends on assumption IDs/open questions: A1, A3.
Required approval gates: plan approval, implementation start.
Dependencies: M1.S1.T1.
Steps:
- Confirm queued snapshot jobs run the full import path.
- Rename or broaden smart-signal set-delta detection/copy from
  Standard-family-only to released set metadata so Commander and supplemental
  set metadata drift can queue snapshot work.
- Keep seed-only `from_file` rejection unchanged.
- Keep pricing refresh matching existing imported prints.
- Update test counts only where fixture expansion changes expected counts.
Validation required:
- `mix test src/test/grimoire/operations_test.exs src/test/grimoire/catalog_refresh_signals_test.exs src/test/grimoire_web/controllers/admin/catalog_import_controller_test.exs src/test/grimoire_web/live/admin_live_test.exs`
Implementation review gate: slice-level implementation subagent review plus
testing/validation subagent review before completion.
Completion evidence: 2026-06-01 `mix test src/test/grimoire/catalog_refresh_signals_test.exs src/test/grimoire_web/controllers/admin/catalog_import_controller_test.exs src/test/grimoire_web/live/admin_live_test.exs` passed with 41 tests, 0 failures.
Review notes: covered by M2 slice implementation/testing review.
Ledger: Broadened smart-signal set delta key/copy to released sets, retained backward-compatible admin display for old persisted signal keys, and updated pricing/admin fixture counts.

##### Task M2.S1.T2: Update Documentation

Status: complete
Write scope: docs only.
Expected files/surfaces:
- `README.md`
- `docs/architecture.md`
Depends on assumption IDs/open questions: A1, A2.
Required approval gates: plan approval, implementation start.
Dependencies: M1.S1.T1.
Steps:
- Replace Standard-family-curated baseline copy with full `default_cards` copy.
- Keep Standard-family language only for ranking, grouping, and counters.
- Update size/count statements after seed regeneration, or mark them as
  generated from the refreshed seed manifest.
Validation required:
- `mix docs`
Implementation review gate: slice-level implementation subagent review plus
testing/validation subagent review before completion.
Completion evidence: 2026-06-01 `mix docs` exited 0 and generated docs; ExDoc warnings remain for existing `docs/catalog-source-roadmap.md` link resolution despite the file existing.
Review notes: final testing review found the owner plan needed closeout evidence; updated here.
Ledger: README and architecture now describe full `default_cards` seed/snapshot behavior, `full_default_cards` import selection, released-set smart signals, and refreshed seed counts.

### Milestone M3: Seed Artifact And Closeout

Goal: leave the committed local seed, tests, docs, and plan ledger consistent.

Exit criteria:
- Seed manifest says full `default_cards`.
- Seed artifact is regenerated; if this cannot be done, execution stops for
  explicit user approval to change scope.
- `mix precommit` passes or any failure is recorded with a blocker.
- Implementation peer review reports no further material findings.

#### Slice M3.S1: Regenerate Seed And Validate

Goal: produce the final repository state and close review/validation gates.
Dependencies: M1, M2.
Implementation notes: avoid committing official Scryfall docs text; generated
seed contains Scryfall payload data already used by the repo's seed workflow.
Validation: final precommit and docs.
Peer review gate: slice-level.
Status: complete.

##### Task M3.S1.T1: Refresh Committed Seed Files

Status: complete
Write scope: committed MTG seed files.
Expected files/surfaces:
- `src/priv/catalog/mtg/default_cards_seed.json.gz`
- `src/priv/catalog/mtg/default_cards_seed_manifest.json`
- `src/priv/catalog/mtg/sets_seed.json`
- `src/priv/catalog/mtg/symbology_seed.json`
Depends on assumption IDs/open questions: A1, A2.
Required approval gates: plan approval, implementation start.
Dependencies: M1.S1, M2.S1 docs terms.
Steps:
- Run `mix catalog.seed.refresh mtg` or use `--from-file` if a cached current
  `default_cards` file is already available.
- Verify manifest `selection`, counts, source URI, and timestamps.
- Record artifact size and counts in the work ledger.
- Stop for explicit user approval if the full committed seed cannot be
  generated or is impractical to keep in git.
Validation required:
- `mix catalog.bootstrap mtg --force` when practical, or focused fixture
  bootstrap tests if full local bootstrap is too slow.
Implementation review gate: slice-level implementation subagent review plus
testing/validation subagent review before completion.
Completion evidence: 2026-06-01 `mix catalog.seed.refresh mtg` completed from `https://data.scryfall.io/default-cards/default-cards-20260601213601.json`; manifest records `selection: "full_default_cards"`, 37,474 Oracle cards, 114,166 prints, 61,400 Standard-family prints, 1,041 sets, and 84 symbols; `mix catalog.bootstrap mtg --force` completed with 37,474 Oracle cards and 114,166 prints after creating/migrating the local dev database; `Catalog.mtg_commander_catalog_ready?/0` returned `true`.
Review notes: final testing review confirmed seed manifest and docs were consistent.
Ledger: Regenerated `src/priv/catalog/mtg/default_cards_seed.json.gz` at about 51 MB plus refreshed manifest, sets seed, and symbology seed.

##### Task M3.S1.T2: Final Validation And Review

Status: complete
Write scope: plan ledger and any final fixes.
Expected files/surfaces:
- `docs/planning/full-scryfall-catalog/owner-plan.md`
Depends on assumption IDs/open questions: A1, A2, A3.
Required approval gates: plan approval, implementation start.
Dependencies: all prior tasks.
Steps:
- Run focused suites after each material fix.
- Run `mix precommit`.
- Run `mix docs` because public docs change.
- Run an implementation peer-review subagent with the plan unit, diff, and known
  risks.
- Run a separate testing/validation review subagent with the validation evidence,
  test list, and seed artifact evidence.
- Fix material findings and rereview until no further material findings remain.
Validation required:
- `mix precommit`
- `mix docs`
Implementation review gate: slice-level implementation subagent review and
testing/validation subagent review, followed by broad rereview when material
findings are fixed.
Completion evidence: `mix docs` exited 0 with existing link-resolution warnings; `mix precommit` passed with Credo clean and 482 tests, 0 failures.
Review notes: testing review found the owner plan was stale; fixed by closing task statuses, validation matrix, seed evidence, and review ledger, then sent for targeted rereview.
Ledger: Added an explicit operations assertion that completed Oban snapshot imports persist `selection: "full_default_cards"` before rerunning validation.

## Validation Matrix

| Requirement | Automated Command/Check | Environment/Data Needed | Manual/Runtime Check | Expected/Actual Evidence | Owner | Status | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Full snapshot import includes non-Standard Commander/supplement cards. | `mix test src/test/grimoire/catalog_test.exs` | Fixture with supplemental-only card. | None. | 2026-06-01: passed with 22 tests, 0 failures. | Codex | passed | Includes `Command Tower` fixture. |
| Seed bootstrap imports the full fixture. | `mix test src/test/grimoire/catalog_test.exs` | Seed fixture manifest and gz fixture. | None. | 2026-06-01: passed with 22 tests, 0 failures. | Codex | passed | Includes direct `refresh_mtg_seed/1` manifest/gzip assertions. |
| Oban/API/admin refresh paths still queue and run snapshot refresh. | `mix test src/test/grimoire/operations_test.exs src/test/grimoire_web/controllers/admin/catalog_import_controller_test.exs` | Test DB and Oban testing mode. | None. | 2026-06-01: operations covered in combined run with 71 tests, 0 failures; admin API covered in admin/signal run with 41 tests, 0 failures; final precommit passed after adding explicit `full_default_cards` assertion to the Oban snapshot import test. | Codex | passed |  |
| Smart-signal refresh continues to detect Scryfall metadata and released set changes. | `mix test src/test/grimoire/catalog_refresh_signals_test.exs src/test/grimoire_web/live/admin_live_test.exs` | Bypass and test DB. | None. | 2026-06-01: passed in admin/signal run with 41 tests, 0 failures. | Codex | passed |  |
| Docs build after README/architecture changes. | `mix docs` | Docs deps. | Review warnings. | 2026-06-01: exited 0 and generated docs; warnings remain for existing ExDoc link-resolution issue around `docs/catalog-source-roadmap.md` despite the file existing. | Codex | passed_with_warnings | Existing warning was also recorded by prior MTG rules-engine plan. |
| Full quality gate. | `mix precommit` | Local Postgres/test environment. | None. | 2026-06-01: passed; Credo clean; 482 tests, 0 failures. | Codex | passed | First run found one order-sensitive browse test after fixture expansion; fixed and reran. |
| Full-catalog import readiness is explicit for Commander. | `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs` | Test DB with full and old/partial import fixtures. | None. | 2026-06-01: passed with 38 tests, 0 failures. | Codex | passed |  |
| Seed artifact reflects full `default_cards`. | `mix catalog.seed.refresh mtg`; manifest inspection. | Network and Scryfall availability, or cached `default_cards`. | Inspect manifest counts and selection. | 2026-06-01: refreshed from `default-cards-20260601213601.json`; manifest has `selection: "full_default_cards"`, 37,474 Oracle cards, 114,166 prints, 61,400 Standard-family prints, 1,041 sets, and 84 symbols. | Codex | passed | `default_cards_seed.json.gz` is about 51 MB. |
| Generated seed can bootstrap the app and satisfy Commander readiness. | `mix catalog.bootstrap mtg --force`; `mix run -e 'IO.inspect(Grimoire.Catalog.mtg_commander_catalog_ready?())'` | Local dev database. | None. | 2026-06-01: created/migrated `grimoire_dev`; bootstrap completed with 37,474 Oracle cards and 114,166 prints; readiness returned `true`. | Codex | passed | Initial bootstrap attempt failed because `grimoire_dev` did not exist; database was then created/migrated and validation passed. |

## Review Ledger

| Date | Unit | Reviewer Lane | Scope | Findings | Disposition | Rereview |
| --- | --- | --- | --- | --- | --- | --- |
| 2026-06-01 | Discovery | Catalog architecture subagent | Seed/refresh design, code surfaces, risks | Found seed and snapshot are both Standard-family scoped; recommended full `default_cards` selection, manifest rename, smart-signal broadening, performance/seed-size caution, and Commander readiness review. | Incorporated into scope, decision log, validation, and risk ledger. | Final broad plan rereview found no material feedback remaining. |
| 2026-06-01 | Discovery | Test coverage subagent | Fixture/test impacts and validation | Found fixture/test coupling to curated counts; recommended supplemental fixture, Dataset/SeedBuilder coverage, stale deletion and pricing regressions, and full-catalog readiness caution. | Incorporated core fixture, selection, refresh, pricing, stale deletion, and Commander full-catalog readiness coverage. | Final broad plan rereview found no material feedback remaining. |
| 2026-06-01 | M1.S1.T1 | Implementation review subagent | Import selection provenance and Commander readiness boundary. | Found seed imports could be marked full before seed regeneration and legacy matching snapshots could skip without full selection. | Fixed by deriving seed selection from manifest and adding selection to currentness checks; added regression tests. | Targeted rereview reported no material findings remain. |
| 2026-06-01 | M3.S1.T2 | Implementation review subagent | Final implementation diff, seed artifacts, docs, and validation evidence. | Found no runtime correctness bugs; identified the same stale owner-plan closeout issue. | Closed plan evidence and validation ledgers. | Targeted rereview reported no material findings remain. |
| 2026-06-01 | M3.S1.T2 | Testing/validation review subagent | Final validation evidence and owner-plan closeout. | Found the implementation evidence was solid, but the owner plan was stale; suggested adding an explicit Oban snapshot import `selection` assertion. | Added the assertion, closed task statuses, validation matrix, seed/bootstrap evidence, and review/work ledgers. | Targeted rereview reported no material findings remain. |

## Work Ledger

| Date | Unit | Update | Evidence | Next Action |
| --- | --- | --- | --- | --- |
| 2026-06-01 | Preflight | Clean worktree on `main`; upstream `origin/main`; previous pivot commit present. | `git status --short` clean; branch `main`; upstream `origin/main`. | Draft plan. |
| 2026-06-01 | Discovery | Found both seed and snapshot imports use the Standard-family selection gate. | `SeedBuilder.build_seed_cards/2`; `Dataset.selection_candidate?/3`; `Catalog.import_dataset/3`. | Review plan. |
| 2026-06-01 | Source check | Current Scryfall bulk metadata has `default_cards` updated 2026-06-01 at about 539 MB and `all_cards` at about 2.51 GB. | `https://api.scryfall.com/bulk-data`. | Default to `default_cards`. |
| 2026-06-01 | Plan review incorporation | Discovery subagent findings incorporated before implementation. | Review ledger updated; scope now includes full snapshot selection and released-set smart signal broadening. | Run broad plan review. |
| 2026-06-01 | Broad plan review | Plan reviewer | Full owner plan after discovery incorporation. | Found seed regeneration could be skipped, Commander readiness lacked an owned deliverable, SeedBuilder validation was too weak, admin signal ownership was incomplete, and peer-review gates were inconsistent. | Incorporated: full seed is hard exit, `catalog_imports.selection` is added, Commander readiness is owned, SeedBuilder direct coverage added, admin LiveView tests added, implementation waits for plan rereview closeout. | Broad rereviews complete. |
| 2026-06-01 | Broad plan rereview 2 | Plan reviewer | Verify prior material plan findings. | Found a selection-token mismatch and review-lane specificity gap. | Standardized `full_default_cards` and made implementation/testing subagent review lanes explicit. | Final broad rereview complete. |
| 2026-06-01 | Final broad plan rereview | Plan reviewer | Verify final plan readiness before implementation. | No material findings remain. | Implementation start approved; M1.S1.T1 marked in progress. | Complete. |
| 2026-06-01 | M1.S1.T1 | Implemented selection provenance and Commander readiness contract. | Added migration/schema/context/readiness changes; `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs` passed with 38 tests, 0 failures. | Start M1.S1.T2 while implementation review runs. |
| 2026-06-01 | M1.S1 | Fixed implementation review findings and completed selection/fixture tasks. | `mix test src/test/grimoire/catalog_test.exs` passed with 22 tests, 0 failures; `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs src/test/grimoire/operations_test.exs` passed with 71 tests, 0 failures. | Run targeted rereview, then continue M2. |
| 2026-06-01 | M2.S1.T1 | Completed released-set refresh signal/admin work. | `mix test src/test/grimoire/catalog_refresh_signals_test.exs src/test/grimoire_web/controllers/admin/catalog_import_controller_test.exs src/test/grimoire_web/live/admin_live_test.exs` passed with 41 tests, 0 failures. | Update docs. |
| 2026-06-01 | M2.S1.T2 | Updated README and architecture for full `default_cards` baseline, `full_default_cards` readiness, released-set smart signals, and refreshed seed counts. | `mix docs` exited 0 with existing ExDoc link-resolution warnings for `docs/catalog-source-roadmap.md`. | Regenerate full seed. |
| 2026-06-01 | M3.S1.T1 | Regenerated committed full Scryfall seed files. | `mix catalog.seed.refresh mtg`; manifest records `full_default_cards`, 37,474 Oracle cards, 114,166 prints, 61,400 Standard-family prints, 1,041 sets, 84 symbols; gzip artifact about 51 MB. | Bootstrap generated seed. |
| 2026-06-01 | M3.S1.T1 | Validated generated seed can bootstrap the dev catalog and satisfy Commander readiness. | First bootstrap failed because `grimoire_dev` did not exist; `mix ecto.create && mix ecto.migrate` succeeded; rerun `mix catalog.bootstrap mtg --force` completed with 37,474 Oracle cards and 114,166 prints; `Catalog.mtg_commander_catalog_ready?/0` returned `true`. | Run final gates. |
| 2026-06-01 | M3.S1.T2 | Final broad gate passed after fixing an order-sensitive browse test caused by the new supplemental fixture. | `mix test src/test/grimoire_web/controllers/catalog_controller_test.exs` passed with 14 tests, 0 failures; `mix precommit` passed with Credo clean and 482 tests, 0 failures. | Complete peer-review rereview. |
| 2026-06-01 | M3.S1.T2 | Testing review found the owner plan was stale and requested explicit closeout evidence. | Review ledger and validation matrix updated; operations test now asserts snapshot import `selection`. | Run targeted validation and targeted rereview. |
| 2026-06-01 | M3.S1.T2 | Targeted implementation and testing rereviews reported no material findings remain. | Testing rereview confirmed plan closeout and assertion; implementation rereview independently ran `mix test src/test/grimoire/operations_test.exs` with 33 tests, 0 failures. | Handoff. |

## Execution Handoff

- First executable task: M1.S1.T1 add import selection provenance and readiness contract.
- Why this is safe to start: user explicitly approved execution, the worktree is
  clean, and the import selection gate is isolated.
- Confidence and blockers: high confidence after broad rereview; no known
  blockers for M1.S1.T1.
- Preconditions to recheck: `git status --short` and plan rereview closeout.
- Revision triggers: user asks for `all_cards`; seed generation is impractical;
  tests show selection semantics are coupled to Standard-family-only behavior.
- Work that must wait for approval: push, deploy, PR, or a switch to
  Scryfall `all_cards`.
- Cheapest validation before coding: focused catalog fixture tests.
- Plan branches intentionally rejected: new source kind, `all_cards` import,
  live per-request Scryfall lookup for Commander cards.
- Recommended branch/worktree: current branch is acceptable unless the user asks
  for a branch.
- Plan update rule during execution: update task statuses, validation evidence,
  review findings, seed counts, and residual risks before final handoff.
- Plan staleness rule: if catalog import code or seed files change outside this
  slice, rerun affected discovery and review.
- Implementation peer-review gate: each completed implementation slice needs an
  implementation subagent review and a separate testing/validation subagent
  review. Material findings require fixes and targeted rereview; final closeout
  requires explicit no-further-material-findings.
- Handoff skill/tool: execute-execution-plan.
- Known blockers: none.
