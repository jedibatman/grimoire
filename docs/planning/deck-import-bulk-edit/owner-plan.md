# Deck Import And Bulk Edit

Status: completed
Owner: Codex
Last updated: 2026-06-02

## Summary

Add deck-list import and bulk update support to the authenticated deck builder.
The first production slice supports the broad cross-site text intersection used
by ManaBox, Moxfield, Archidekt, MTGGoldfish, MTG Arena-style exports, and
MTGO-style text: pasted text or text-like file upload, line-oriented quantities,
optional set/collector hints, and explicit deck sections. The feature is
preview-first and library-first: parse and resolve without mutation, show
unresolved/ambiguous/ignored lines, then apply a user-selected mode through one
scoped Decks transaction.

The user explicitly asked to create and execute this plan in the same request.
Implementation may begin after plan peer-review closeout is recorded here.

## Intent And Confidence Check

- Explicit ask: create a comprehensive execution plan, research broadly
  supported deck import formats from sites like Moxfield, Archidekt, and
  ManaBox, support file upload or pasted text, support bulk edit/update, then
  execute the plan with subagents and peer review.
- Inferred goal: make Grimoire's deck builder practical for real Commander and
  constructed deck workflows by accepting decklists users already have in other
  builders, while keeping the current local-catalog and Commander data model
  honest.
- Explicit constraints and excluded intent: use `create-execution-plan`,
  `execute-execution-plan`, subagents for design/discovery/implementation/review,
  preserve unrelated dirty work, and keep deck work inside the authenticated
  LiveView surface unless a later API contract is explicitly requested.
- Ambiguous areas and rework risk: "formats" could mean every export artifact
  including CSV and MTGO `.dek`; external research found the broadly portable
  deck format is text, while CSV and `.dek` are structured, tool-specific, and
  better treated as later exact-printing/collection import work.
- Repo-evidenced facts: `/decks/:id` is the current deck-builder route; deck
  entries are Oracle-card rows by `mainboard`, `sideboard`, and `maybeboard`;
  Commander-designated cards live only in `deck_commanders`; there is no deck
  REST API and no exact/batch catalog resolver today.
- Intent confidence: high for paste/file text import and bulk update; medium for
  deferring CSV/structured `.dek` exact-printing import because that is a
  material first-slice scope cut from the broad ecosystem survey.
- Approval to implement: yes in chat; plan-review/rereview closeout recorded
  with text-list first-slice scope locked in this plan.
- Revision triggers: user requires CSV/`.dek` in the first slice; text import
  cannot handle representative Moxfield/Archidekt/ManaBox exports; exact-name
  catalog resolution proves unsafe without extra persisted aliases.

## Discovery Summary

- Sources inspected:
  - `README.md`
  - `docs/architecture.md`
  - `docs/planning/full-scryfall-catalog/owner-plan.md`
  - `docs/planning/mtg-rules-engine/owner-plan.md`
  - `src/lib/grimoire/decks.ex`
  - `src/lib/grimoire/decks/deck.ex`
  - `src/lib/grimoire/decks/entry.ex`
  - `src/lib/grimoire/decks/commander.ex`
  - `src/lib/grimoire/decks/report.ex`
  - `src/lib/grimoire/decks/simulation.ex`
  - `src/lib/grimoire/decks/commander_validation_report.ex`
  - `src/lib/grimoire/catalog.ex`
  - `src/lib/grimoire_web/live/deck_live/show.ex`
  - `src/lib/grimoire_web/live/deck_live/form.ex`
  - `src/lib/grimoire_web/router.ex`
  - `src/test/grimoire/decks_test.exs`
  - `src/test/grimoire/catalog_test.exs`
  - `src/test/grimoire_web/live/deck_live_test.exs`
  - `src/test/support/fixtures/deck_fixtures.ex`
  - `src/test/support/fixtures/catalog_fixtures.ex`
- External format sources:
  - ManaBox import/export guide: `https://www.manabox.app/guides/decks/import-export/`
  - MTG Arena official import instructions: `https://mtgarena-support.wizards.com/hc/en-us/articles/360049857771-Importing-a-Deck`
  - MTGGoldfish deck export menus and Arena export pages: `https://www.mtggoldfish.com/deck/3433494` and `https://www.mtggoldfish.com/deck/arena_download/7758220`
  - MTGO deckbuilding import/export docs: `https://www.mtgo.com/getting-started/getting-started-deckbuilding`
  - MTGGoldfish supported CSV import formats: `https://www.mtggoldfish.com/help/import_formats`
  - Archidekt forum/search evidence for export/import and bulk-edit behavior.
  - Moxfield community/wiki/search evidence for export/bulk-edit behavior.
- Runtime/ownership path:
  - `/decks/:id` mounts `DeckLive.Show`.
  - `DeckLive.Show` calls `Decks.fetch_deck_report/2`, then renders deck
    entries, Commander validation, ownership/value analytics, and deck lab.
  - Single-card deck editing currently calls `Decks.add_or_update_entry/3`,
    `Decks.update_entry_quantity/4`, `Decks.remove_entry/3`,
    `Decks.add_commander/3`, and `Decks.remove_commander/3`.
  - Catalog search uses `Catalog.search_mtg_oracle_cards/1`, which is fuzzy and
    display-oriented rather than safe for bulk import resolution.
- Current behavior:
  - Deck entries are concept-level Oracle-card rows and preserve only section and
    quantity, not exact printing, finish, category, or tags.
  - Duplicate single-card adds replace the quantity in that deck/section/card
    row.
  - Commander designation deletes matching deck entries in the same transaction.
  - Deck lab intentionally models mainboard only.
- Constraints and test surfaces:
  - Import must respect authenticated ownership and should not introduce a
    public `/api/v1` deck-import contract in this slice.
  - Commander section input must write `deck_commanders`, not a `deck_entries`
    pseudo-section.
  - Bulk apply must be transactional because unique constraints are per
    `deck_id`, `section`, and `oracle_card_id`.
  - Tests should cover parser, catalog resolver, preview, apply modes, LiveView
    paste/file flows, and preservation of existing report/Commander behavior.
- Unresolved unknowns:
  - Exact Moxfield and Archidekt rich-tag grammars are not stable enough to
    promise round-trip support.
  - CSV and `.dek` support need a separate structured-import design if exact
    printings or collection metadata become required.

## Format Compatibility Matrix

| Source / Input Type | Common Shape | Section Markers | Set / Collector | Tags/Categories | First Slice |
| --- | --- | --- | --- | --- | --- |
| Universal plain text / MTGO-ish | `4 Lightning Bolt`, `4x Lightning Bolt` | main by default, `Sideboard`, `SB`, `Commander`, `Companion` | optional or absent | not portable | yes |
| MTG Arena / MTGGoldfish Arena | `1 Card Name`, `1 Card Name (SET) 123`; metadata headers like `About`, `Name`, `Deck` | `Deck`, `Sideboard`, `Commander` for Commander/Brawl exports | common but optional | none | yes |
| ManaBox text | `4 Tarmogoyf`, `3 Verdant Catacombs (MH2) 260` | grouped exports vary | optional `(SET) number` | grouped output, not portable | yes |
| Moxfield text/bulk edit | practical export is text, often MTGO/Arena/plain | app has main/side/maybe/commander | export dependent | local/global tags are tool-specific | text only |
| Archidekt text/Arena export | simple text plus possible adornments such as `*F*`, `[Category]`, `^Label,#color^` | import/export may use deck categories | optional | rich adornments are tool-specific | strip/ignore adornments |
| TappedOut / MTGO export | `QTY Name` | main/side/maybe/acquireboard vary | optional | not portable | text only |
| CSV and MTGO `.dek` | structured columns or MTGO file format | tool-specific | stronger exact-print support | tool-specific | deferred |

## Scope

- In scope:
  - Parser for pasted text and uploaded text-like files.
  - Accepted upload extensions/content types: `.txt`, `.dec`, `.deck`, and
    `.list`. Extensionless uploads, `.dek`, and `.csv` are rejected in this
    slice with explicit unsupported-format messages.
    This avoids implying full MTGO `.dek` or structured CSV support.
  - Line grammar:
    `<quantity>[x] <card name> [(SET)|[SET]] [collector-number]` with optional
    bullets, comments, Archidekt/Moxfield-like ignored adornments, and section
    headers.
  - Recognized headers:
    `Deck`, `Main`, `Main Deck`, `Maindeck`, `Mainboard`, `Sideboard`, `SB`,
    `Commander`, `Commanders`, `Companion`, `Maybeboard`, `Maybe`, `Considering`,
    `Tokens`, `About`, `Name`, `Format`.
  - Parser output that preserves line number, raw line, normalized section,
    quantity, card name, optional set/collector, role, and ignored metadata.
  - Exact batch catalog resolution with cardinality rules:
    by case-insensitive set code plus normalized collector number when both are
    present, otherwise by normalized Oracle-card name or exact face name.
    Candidate filtering must use `game: mtg`, `provider: scryfall`, and the same
    special-card exclusions used by browse/search for art-series and memorabilia
    rows. One Oracle-card ID resolves; zero candidates are unresolved; multiple
    Oracle-card IDs are ambiguous; multiple print candidates for one Oracle-card
    ID resolve to that Oracle-card ID and emit a print-ambiguity warning.
  - Preview state in LiveView with counts for resolved, invalid, ignored,
    unresolved, ambiguous, commander, mainboard, sideboard, and maybeboard rows.
  - Apply modes:
    `replace_all`, `replace_touched_sections`, and `merge_add`.
  - Preview/apply safety:
    preview must include a normalized-source hash, selected apply mode, per-zone
    mutation counts, and a deck-content fingerprint covering current
    `deck_entries` and `deck_commanders`. `Decks.apply_import/4` must refetch
    the scoped deck in the transaction and abort before deletion if the current
    fingerprint differs from the preview fingerprint or if the submitted mode
    differs from the previewed mode.
  - Bulk edit/update on an existing deck through the same parser/preview/apply
    contract.
  - Commander rows apply through `deck_commanders`; same-card command-zone plus
    normal-entry duplicates are blocking preview issues in this slice. Companion
    rows are preserved as `sideboard` entries with a warning because there is no
    companion model yet.
  - Documentation updates in `README.md` and `docs/architecture.md`.
- Out of scope:
  - Public REST deck-import endpoints.
  - Fetching Moxfield/Archidekt/ManaBox URLs directly.
  - CSV import/export.
  - Full MTGO `.dek` parsing or exact MTGO object IDs. `.dek` uploads are
    rejected in the first slice rather than partially parsed.
  - Exact print preservation in deck entries; current deck entries remain
    Oracle-card concepts.
  - Category/tag round-tripping.
  - Collection import or acquisition list import.
  - Rules-engine simulation changes.
- Public/interface changes:
  - New pure-ish deck import modules under `src/lib/grimoire/decks/`.
  - New `Decks.preview_import/3` and `Decks.apply_import/4` context functions.
  - New catalog exact/batch resolver for local MTG Oracle-card import use.
  - `/decks/:id` gains an authenticated import/bulk edit panel with paste and
    file upload inputs.
- Assumptions/defaults:
  - A1: Text decklists are the first supported broad format; CSV and structured
    `.dek` exact-printing support wait. The implementation must reject CSV and
    structured `.dek` inputs explicitly instead of partially parsing them.
  - A2: Replace modes are preview-gated and do not apply if any parsed card row
    is invalid, unresolved, or ambiguous.
  - A3: `merge_add` means add quantities to existing entries; replace modes set
    quantities to the previewed decklist quantities.
  - A4: Commander headers designate command-zone rows only for `:commander`
    decks in this first slice. Commander headers in Brawl, Oathbreaker, or other
    formats are blocking preview issues until those format-specific command-zone
    semantics are modeled.
  - A5: Uploaded files are small user inputs; enforce `max_entries: 1`,
    `max_file_size: 128_000` bytes, UTF-8 text-only decoding, BOM/CRLF
    normalization, and a 1,000-line parser guard.

## Decision Log

| Date | Decision | Source | Alternatives Considered | Confidence | Impact |
| --- | --- | --- | --- | --- | --- |
| 2026-06-02 | Implement text-list import first, not CSV or structured `.dek`. | External research and current deck-entry concept model. | CSV first; full `.dek`; URL import. | High | Covers broad site exports without adding exact-printing schema. |
| 2026-06-02 | Add import/bulk edit to `/decks/:id` instead of a public API. | Current Deck Lab shape and docs. | `/api/v1/decks/import`; separate route. | High | Keeps auth/session model simple and avoids premature API contract. |
| 2026-06-02 | Use preview-before-apply and block apply on invalid/unresolved/ambiguous card rows. | Data-loss risk from replace modes. | Best-effort partial import. | High | Prevents silent destructive bulk updates. |
| 2026-06-02 | Commander headers write `deck_commanders`; deck entries remain `mainboard`, `sideboard`, `maybeboard`. | Existing MTG rules-engine owner plan and schema. | Add `command_zone` entry section. | High | Preserves Commander simulation foundation. |
| 2026-06-02 | Exact set/collector hints resolve to one Oracle-card outcome with explicit cardinality handling. | External formats and non-unique local print indexes. | Store exact print on deck entries; use fuzzy first result. | High | Avoids unsafe guesses while preserving current deck-entry concept model. |
| 2026-06-02 | `.dek` and CSV uploads are rejected in the first slice. | Plan review and MTGO distinction between text files and game-specific `.dek`. | Treat `.dek` as text; add full `.dek` parser now. | High | Prevents partial parsing of structured files under destructive replace modes. |
| 2026-06-02 | Apply requires matching deck-content fingerprint and previewed mode. | Plan review data-loss findings. | Recompute preview only; trust deck `updated_at`; allow stale apply. | High | Prevents preview/apply races from deleting user edits. |
| 2026-06-02 | `replace_all`, `replace_touched_sections`, and `merge_add` use explicit deletion-count semantics. | Plan review data-loss findings. | Best-effort replace; implicit touched sections. | High | Makes destructive effects visible and testable before apply. |

## Assumption Ledger

| ID | Assumption | Basis | Confidence | If Wrong | Reversibility | Needs User Approval? | Retirement Trigger | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A1 | Text decklists are the first supported broad format; CSV and structured `.dek` wait and are rejected explicitly. | External research shows text is the common intersection and current decks do not persist exact print metadata; plan review flagged partial `.dek` parsing as unsafe. | Medium | Need parser branch and possibly schema for exact printings. | Medium | No; user asked to execute and this plan records the scope cut. | User requires CSV/`.dek` before accepting feature. | active |
| A2 | Apply is blocked by unresolved, ambiguous, or invalid parsed card rows. | Bulk replace can lose data if a line is guessed wrong. | High | Users may prefer partial import. | High | No | User asks for best-effort import. | active |
| A3 | `merge_add` increments existing quantities; replace modes set quantities. | Bulk edit/update language implies both add and replacement workflows. | Medium | Users may expect merge to overwrite. | High | No | UI tests or user feedback shows label confusion. | active |
| A4 | Commander headers are command-zone designations only for `:commander` decks in this slice. | Existing deck_commanders and Commander validation contract; Brawl/Oathbreaker command-zone rules are not modeled in this importer. | High | Need per-format commander role support for Brawl/Oathbreaker. | Medium | No | Importing Brawl/Oathbreaker exposes desired commander behavior. | active |
| A5 | File uploads are limited to one UTF-8 text-like file, 128 KB, and 1,000 parsed lines. | Decklists are small text artifacts and upload needs bounded memory/UX behavior. | High | Huge lists need higher limits. | High | No | Real file upload rejected despite valid deck workflow. | active |

## Open Questions

| Question | Why It Matters | Blocking? | Owner | Status |
| --- | --- | --- | --- | --- |
| Should CSV and full MTGO `.dek` support ship in this first slice? | Would add structured parser work and exact-printing decisions. | No | User | Defaulted out and explicitly rejected under A1; revise if user objects. |
| Should imported sideboards be accepted for Commander decks? | Commander construction rejects sideboards, but many external exports use sideboard-like zones. | No | Codex | Accept sideboard rows, then existing Commander validation warns/errors; do not special-case. |
| Should categories/tags survive import? | Moxfield/Archidekt users may rely on categories. | No | Future | Deferred until Grimoire has deck-entry tags/categories. |

## Approval And Readiness Gates

| Gate | Required Before | Status | Approval Source | Blocking Conditions | Evidence |
| --- | --- | --- | --- | --- | --- |
| Plan approval | Code edits | approved | User requested create+execute in same turn. | None. | This plan and review ledger. |
| Material assumption approval | Tasks depending on A1-A5 | approved by default | Repo evidence and user execution request. | User contradicts assumptions. | Assumption ledger. |
| Implementation start | First executable task | approved | User requested execution. | None. | Review ledger. |
| Deploy/staging | Push or deploy | pending | Not requested. | User requests deploy/push. | None. |

## Checkpoint / Commit / Deploy Policy

- Commit policy: do not commit unless the user asks. Keep the working tree ready
  to commit and preserve existing unrelated dirty files.
- Push/PR policy: no push or PR without explicit user request.
- Staging/deploy policy: no deploy in this slice. Local Docker/browser smoke is
  useful only after LiveView tests pass.
- Rollback or recovery notes: parser/context/UI changes can be reverted without
  touching existing deck data; apply modes mutate only existing user deck rows
  and should be covered by transactions.

## Plan Tree

- Milestone M1: Import contracts and parsing.
  - Slice M1.S1: Text parser and preview structs.
    - Task M1.S1.T1: Add parser/result structs and line grammar tests.
    - Task M1.S1.T2: Add exact/batch catalog resolver and tests.
- Milestone M2: Preview fingerprints and transactional deck apply.
  - Slice M2.S1: Deck context preview/apply API.
    - Task M2.S1.T1: Add `Decks.preview_import/3`.
    - Task M2.S1.T2: Add `Decks.apply_import/4` with replace/merge modes.
- Milestone M3: Browser import and bulk edit.
  - Slice M3.S1: `/decks/:id` paste and file upload panel.
    - Task M3.S1.T1: Add LiveView state/events for paste preview/apply.
    - Task M3.S1.T2: Add LiveView upload handling and validation.
    - Task M3.S1.T3: Update browser tests.
- Milestone M4: Docs, validation, and review.
  - Slice M4.S1: Documentation and final gates.
    - Task M4.S1.T1: Update README and architecture docs.
    - Task M4.S1.T2: Run validation and implementation peer review.

## Dependency And Concurrency Map

| Unit | Depends On | Can Run In Parallel With | Write Scope | Blocking Notes |
| --- | --- | --- | --- | --- |
| M1.S1.T1 | Plan review | M1.S1.T2 only after parser contract is named | `src/lib/grimoire/decks/import*.ex`, `src/test/grimoire/deck_import*_test.exs` | Shared contract; local owner preferred. |
| M1.S1.T2 | M1.S1.T1 result shape | None | `src/lib/grimoire/catalog.ex`, `src/test/grimoire/catalog_test.exs` | Catalog file already has unrelated dirty pricing changes; preserve carefully. |
| M2.S1.T1 | M1.S1 | None | `src/lib/grimoire/decks.ex`, import modules, tests | Preview result feeds UI. |
| M2.S1.T2 | M2.S1.T1 | None | `src/lib/grimoire/decks.ex`, tests | Transactional shared write scope; one owner. |
| M3.S1.T1 | M2.S1 | None | `src/lib/grimoire_web/live/deck_live/show.ex`, tests | Same LiveView file; one owner. |
| M3.S1.T2 | M3.S1.T1 | None | same LiveView file/tests | Coupled with UI state. |
| M3.S1.T3 | M3.S1.T1-T2 | None | `src/test/grimoire_web/live/deck_live_test.exs` | UI tests validate both inputs. |
| M4.S1.T1 | M1-M3 final behavior | None | `README.md`, `docs/architecture.md` | Docs depend on final upload limits, apply modes, rejected formats, and UI behavior. |
| M4.S1.T2 | All implementation | None | plan ledger only | Requires full validation and review. |

## Apply Mode Deletion Matrix

| Mode | `mainboard` entries | `sideboard` entries | `maybeboard` entries | `deck_commanders` | Notes |
| --- | --- | --- | --- | --- | --- |
| `merge_add` | add to existing quantities, never delete | add to existing quantities, never delete | add to existing quantities, never delete | add new commanders, never delete existing commanders | Duplicate imported rows aggregate before apply. Existing commander duplicates are blocking if also imported as normal entries. |
| `replace_touched_sections` | replace only when the preview contains at least one mainboard row | replace only when the preview contains at least one sideboard row or companion row | replace only when the preview contains at least one maybeboard row | replace only when the preview contains at least one commander row | Metadata, token, ignored, invalid, unresolved, and ambiguous rows do not mark a section touched. Preview must show delete/add/update counts for every touched zone. |
| `replace_all` | delete all existing rows, then insert preview rows | delete all existing rows, then insert preview rows | delete all existing rows, then insert preview rows | delete all existing commanders, then insert preview commanders | Requires complete preview, matching fingerprint, matching previewed mode, and visible per-zone delete counts. |

## Milestones

### Milestone M1: Import Contracts And Parsing

Goal: produce deterministic parsed decklist data and exact local-catalog
resolution without mutating decks.

Exit criteria:
- Parser handles representative text from ManaBox, Moxfield/Magic Online text,
  Archidekt-adorned text, MTGGoldfish/Arena metadata headers, and section
  markers.
- Parser emits invalid/ignored rows with line numbers.
- Catalog resolver can resolve by set/collector, exact Oracle-card name, and
  face name; missing and ambiguous cases remain explicit.
- Catalog-not-synced state is a mandatory blocking preview condition, not an
  optional resolver edge case.

#### Slice M1.S1: Text Parser And Resolver

Goal: stable parse/resolve contracts for later preview/apply/UI work.
Dependencies: plan review.
Implementation notes: keep parser independent from Repo; keep resolver in
Catalog/Decks boundary, not inside the LiveView.
Validation: `mix test src/test/grimoire/deck_import_test.exs src/test/grimoire/catalog_test.exs`.
Peer review gate: slice-level.
Status: in_progress.

##### Task M1.S1.T1: Add Parser And Result Structs

Status: completed
Write scope: `src/lib/grimoire/decks/import*.ex`, parser tests.
Expected files/surfaces: new import parser module(s), new focused test file.
Depends on assumption IDs/open questions: A1, A2, A5.
Required approval gates: plan review closeout.
Dependencies: none after plan review.
Steps:
- Add parse row/result structs with line number, raw line, section, role,
  quantity, name, set code, collector number, status, and messages.
- Recognize headers, metadata blocks, comments, bullets, `qty`, `qtyx`, and
  optional set/collector suffixes.
- Strip known non-portable adornments while preserving card names with commas,
  apostrophes, and `//`.
- Reject CSV-looking input and structured `.dek` content with blocking
  unsupported-format outcomes.
- Enforce UTF-8, BOM/CRLF normalization, and 1,000-line guard in parser boundary
  helpers used by LiveView upload handling.
Validation required: parser fixture tests for all supported shape categories.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire/deck_import_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Added parser/result structs and parser tests for text exports,
  headers, comments, adornments, CSV/`.dek`, UTF-8, and size guards.

##### Task M1.S1.T2: Add Exact/Batch Catalog Resolver

Status: completed
Write scope: `src/lib/grimoire/catalog.ex`, catalog resolver tests.
Expected files/surfaces: public catalog helper for import-safe lookup.
Depends on assumption IDs/open questions: A2.
Required approval gates: plan review closeout.
Dependencies: M1.S1.T1 parse shape.
Steps:
- Add a batch resolver that accepts parsed rows or normalized lookup keys.
- Prefer exact print by normalized set code and collector number when both are
  present.
- Otherwise resolve by normalized Oracle-card name or exact face name.
- Return explicit resolved, unresolved, ambiguous, catalog-unavailable, and
  print-ambiguity-warning outcomes according to cardinality:
  one Oracle-card ID resolves; zero candidates unresolved; multiple Oracle-card
  IDs ambiguous; multiple print candidates for one Oracle-card ID resolve with a
  warning.
Validation required: catalog tests for set/collector, name, face name,
  ambiguous duplicate names, face-name collisions, art-series/memorabilia
  exclusions, duplicate set/collector candidates, set-code case normalization,
  collector-number normalization, and mandatory not-synced catalog state.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire/deck_import_test.exs src/test/grimoire/catalog_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Added exact batch resolver with catalog-not-synced,
  name/face/print-hint resolution, ambiguity, special-card exclusion, and
  duplicate-print warning coverage.
Ledger:

### Milestone M2: Preview Fingerprints And Transactional Deck Apply

Goal: turn a resolved preview into scoped deck mutations with clear replace and
merge semantics.

Exit criteria:
- `Decks.preview_import/3` returns a non-mutating preview with source hash,
  apply-mode eligibility, deck-content fingerprint, and per-zone mutation counts.
- `Decks.apply_import/4` applies only complete previews and rejects stale,
  incomplete, cross-user, invalid, unresolved, or ambiguous input.
- Commander rows use `deck_commanders`; companion rows produce warnings and
  sideboard rows.
- Apply aborts before any delete/insert if the current deck fingerprint or
  submitted mode differs from the preview.

#### Slice M2.S1: Deck Context Preview/Apply API

Goal: context-level import support independent from the LiveView.
Dependencies: M1.S1.
Implementation notes: apply inside a scoped `Repo.transaction`; replacement
deletes scoped rows before inserting replacement rows only after
fingerprint/mode checks pass; merge increments quantities.
Validation: `mix test src/test/grimoire/decks_test.exs`.
Peer review gate: slice-level.
Status: completed.

##### Task M2.S1.T1: Add Preview API

Status: completed
Write scope: `src/lib/grimoire/decks.ex`, import modules, tests.
Expected files/surfaces: `Decks.preview_import/3` and preview structs.
Depends on assumption IDs/open questions: A1, A2.
Required approval gates: plan review closeout.
Dependencies: M1.S1.
Steps:
- Parse text, resolve catalog rows, aggregate duplicate card/section/role rows,
  and compute summary counts.
- Include mode eligibility and blocking issues.
- Compute deck-content fingerprint from sorted `deck_entries` and
  `deck_commanders`; do not rely on `decks.updated_at`.
- Compute mutation counts for each apply mode.
- Preserve ignored metadata and warnings for UI.
Validation required: Decks tests for non-mutating preview and scoped ownership.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire/deck_import_test.exs src/test/grimoire/catalog_test.exs src/test/grimoire/decks_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Added `Decks.preview_import/3` with source hash,
  deck-content fingerprint, completion state, blocking issues, and mutation
  counts.

##### Task M2.S1.T2: Add Apply API

Status: completed
Write scope: `src/lib/grimoire/decks.ex`, import modules, tests.
Expected files/surfaces: `Decks.apply_import/4`.
Depends on assumption IDs/open questions: A2, A3, A4.
Required approval gates: plan review closeout.
Dependencies: M2.S1.T1.
Steps:
- Implement `replace_all`, `replace_touched_sections`, and `merge_add`.
- Enforce complete preview before apply.
- Re-fetch the deck in the transaction, recompute fingerprint, and abort before
  mutation on stale preview.
- Require submitted mode to match the previewed mode and mutation-count summary.
- Insert/update entries and commanders transactionally.
- Ensure commander rows are never silently cleaned from normal deck entries when
  the source includes the same Oracle-card ID in both command zone and a normal
  section; block the preview instead.
Validation required: context tests for all apply modes, commander separation,
  duplicate aggregation, stale preview after add/update/remove entry, stale
  preview after commander change, non-owner apply, and blocking issues.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire/deck_import_test.exs src/test/grimoire/catalog_test.exs src/test/grimoire/decks_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Added `Decks.apply_import/4` with `merge_add`,
  `replace_touched_sections`, `replace_all`, fingerprint stale-preview checks,
  mode mismatch checks, owner checks, and commander separation tests.

### Milestone M3: Browser Import And Bulk Edit

Goal: expose paste and file-upload import/update in the authenticated deck page
with preview-first UX.

Exit criteria:
- `/decks/:id` has a single-column import/bulk-edit panel.
- Users can paste text, preview, pick an apply mode, and apply.
- Users can upload a supported text-like file and preview/apply the same way.
- Preview shows blocking issues and does not enable apply until complete.
- After apply, deck report, Commander validation, and deck lab refresh.
- Upload rejects extensionless, `.csv`, `.dek`, oversized, binary, and
  non-UTF-8 files with clear copy and reset behavior.

#### Slice M3.S1: Deck LiveView Import Panel

Goal: LiveView paste/file panel backed by the context API.
Dependencies: M2.S1.
Implementation notes: avoid nested cards and oversized explanatory copy; keep
the panel utilitarian and close to current deck-builder style. Use LiveView
uploads with `max_entries: 1`, `max_file_size: 128_000`, server-side text-like
extension checks, UTF-8 decoding, and parser line-count guard.
Validation: `mix test src/test/grimoire_web/live/deck_live_test.exs`.
Peer review gate: slice-level.
Status: completed.

##### Task M3.S1.T1: Add Paste Preview/Apply UI

Status: completed
Write scope: `src/lib/grimoire_web/live/deck_live/show.ex`, LiveView tests.
Expected files/surfaces: render panel, preview event, apply event.
Depends on assumption IDs/open questions: A2, A3, A4.
Required approval gates: plan review closeout.
Dependencies: M2.S1.
Steps:
- Add import assigns, form state, preview summary, blocking issue rendering,
  deletion/add/update counts, stale-preview messaging, and apply-mode controls.
- Wire paste text preview to `Decks.preview_import/3`.
- Wire apply to `Decks.apply_import/4` and refresh deck assigns.
Validation required: LiveView tests for paste preview/apply and blocked apply.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire_web/live/deck_live_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Added one-column import panel, paste preview/apply, apply-mode
  controls, issue rendering, mutation counts, and stale/incomplete apply copy.

##### Task M3.S1.T2: Add File Upload Input

Status: completed
Write scope: same LiveView and tests.
Expected files/surfaces: upload config, file preview event, extension/size
guards.
Depends on assumption IDs/open questions: A1, A5.
Required approval gates: plan review closeout.
Dependencies: M3.S1.T1.
Steps:
- Add LiveView upload configuration for decklist files with server-side
  accepted-extension checks for `.txt`, `.dec`, `.deck`, `.list`; one file;
  128 KB max.
- Read uploaded text safely and route to the same preview API.
- Render upload errors with explicit file-format copy.
- Reject extensionless, `.csv`, `.dek`, binary, non-UTF-8, and oversized uploads; clear/retry
  state after rejection.
Validation required: LiveView upload tests with a `.txt` or `.dec` fixture and
  rejected extensionless, `.csv`, `.dek`, binary/non-UTF-8, and oversized files.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire_web/live/deck_live_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Added file preview using the same preview API and automated
  coverage for accepted `.txt`, extensionless, `.csv`, `.dek`, invalid UTF-8,
  and oversized uploads.

##### Task M3.S1.T3: Refresh Existing Browser Expectations

Status: completed
Write scope: `src/test/grimoire_web/live/deck_live_test.exs`.
Expected files/surfaces: existing show-page tests updated for new panel.
Depends on assumption IDs/open questions: none.
Required approval gates: plan review closeout.
Dependencies: M3.S1.T1-T2.
Steps:
- Update existing render assertions to include import/bulk edit affordances.
- Ensure existing single-card search, commander, analytics, and deck-lab tests
  still pass.
Validation required: full deck LiveView test file.
Implementation review gate: slice-level.
Completion evidence: `mix test src/test/grimoire_web/live/deck_live_test.exs` passed.
Review notes:
Ledger:
- 2026-06-02: Existing deck show tests pass with the new import panel present.

### Milestone M4: Documentation, Validation, And Review

Goal: document the feature, run full validation, and record implementation
review closeout.

Exit criteria:
- README and architecture document the import/bulk edit behavior and deferred
  formats.
- Focused tests and `mix precommit` pass.
- Implementation peer review records no further material findings.

#### Slice M4.S1: Docs And Closeout

Goal: complete handoff artifacts and validation.
Dependencies: M1-M3.
Implementation notes: keep docs concise; do not overstate CSV or exact-printing
support.
Validation: focused tests plus `mix precommit`.
Peer review gate: slice-level.
Status: pending.

##### Task M4.S1.T1: Update Docs

Status: completed
Write scope: `README.md`, `docs/architecture.md`.
Expected files/surfaces: Deck lab/building sections.
Depends on assumption IDs/open questions: A1.
Required approval gates: plan review closeout.
Dependencies: M1-M3 final behavior.
Steps:
- Document paste/file text import.
- Document replace/merge modes and preview-first blocking behavior.
- Document deferred CSV/structured `.dek` and tag/category support, including
  explicit first-slice upload rejection for `.csv`/`.dek`.
Validation required: docs reviewed with final implementation.
Implementation review gate: slice-level.
Completion evidence: README and `docs/architecture.md` updated with import
behavior, apply modes, blocked formats, and no-public-API boundary.
Review notes:
Ledger:
- 2026-06-02: Updated deck lab/building docs after final implementation shape.

##### Task M4.S1.T2: Final Validation And Implementation Peer Review

Status: completed
Write scope: plan ledger only.
Expected files/surfaces: this owner plan review/validation/work ledgers.
Depends on assumption IDs/open questions: none.
Required approval gates: implementation review.
Dependencies: M1-M4.S1.T1.
Steps:
- Run focused tests and `mix precommit`.
- Use subagent implementation review.
- Fix material findings and rerun affected validation.
- Record no-further-material-findings closeout.
Validation required: exact command evidence in validation matrix.
Implementation review gate: slice-level.
Completion evidence: focused suite and `mix precommit` passed; implementation
rereview closed with no material findings.
Review notes:
Ledger:
- 2026-06-02: Implementation review found destructive-apply concurrency and
  Companion-warning gaps. Added child-table locking in import apply and
  `:companion_as_sideboard` warning coverage. Rereview closed with no material
  findings.

## Validation Matrix

| Requirement | Automated Command/Check | Environment/Data Needed | Manual/Runtime Check | Expected/Actual Evidence | Owner | Status | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Text parser handles broad supported shapes | `mix test src/test/grimoire/deck_import_test.exs` | local test fixtures | none | Focused suite passed: 77 tests, 0 failures. Parser accepts quantity/name, `x`, set/collector, headers, comments, adornments, Companion warnings, invalid lines, CSV, and structured `.dek`. | Codex | passed |  |
| Catalog resolver is import-safe | `mix test src/test/grimoire/catalog_test.exs` | catalog fixtures | none | Focused suite passed: 77 tests, 0 failures. Exact print/name/face resolution, cardinality warnings, special-card exclusions, catalog-not-synced, ambiguous, and missing states pass. | Codex | passed |  |
| Deck preview/apply is scoped and transactional | `mix test src/test/grimoire/decks_test.exs` | DB/catalog fixtures | none | Focused suite passed: 77 tests, 0 failures. Preview non-mutating; apply modes mutate only scoped deck; incomplete preview blocked; stale preview and non-owner apply rejected before mutation. | Codex | passed | Child-table lock added after peer review. |
| Browser paste import works | `mix test src/test/grimoire_web/live/deck_live_test.exs` | DB/catalog fixtures | optional local browser smoke | Focused suite passed: 77 tests, 0 failures. Paste preview/apply updates deck and refreshes report. | Codex | passed |  |
| Browser file upload works | `mix test src/test/grimoire_web/live/deck_live_test.exs` | upload fixture | optional local browser smoke | Focused suite passed: 77 tests, 0 failures. Text-like file preview/apply works; extensionless, `.csv`, `.dek`, oversized, binary/non-UTF-8 uploads rejected. | Codex | passed |  |
| Existing deck builder behavior preserved | `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs` | DB/catalog fixtures | none | Focused suite passed: 77 tests, 0 failures. Single-card editing, commander, analytics, and lab tests still pass. | Codex | passed |  |
| Replace data-loss protections | `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs` | DB/catalog fixtures | none | Focused suite passed: 77 tests, 0 failures. Per-zone counts, stale preview, child-table apply lock, duplicate commander/mainboard rows, and unsupported format apply are covered. | Codex | passed |  |
| Full repo gate | `mix precommit` | local Postgres/assets as repo expects | none | Credo found no issues; full suite passed: 502 tests, 0 failures. | Codex | passed |  |

## Review Ledger

| Date | Unit | Reviewer Lane | Scope | Findings | Disposition | Rereview |
| --- | --- | --- | --- | --- | --- | --- |
| 2026-06-02 | Discovery | repo explorer | Deck builder runtime, APIs, risks, test surfaces | Identified need for parser/preview/apply APIs, exact resolver, commander separation, transactional apply | n/a |
| 2026-06-02 | Discovery | format researcher | External decklist formats from ManaBox, Moxfield, Archidekt, MTGGoldfish, MTGO/Arena | Identified text-list intersection and deferred CSV/structured `.dek` | n/a |
| 2026-06-02 | Plan | broad reviewer | Durable plan quality, intent, sequencing, tests, rollout | Found `.dek` contradiction, premature scope lock, missing stale-preview mechanism, underspecified command-zone replacement, optional catalog-not-ready tests, unsafe docs concurrency | Incorporated; broad rereview required |
| 2026-06-02 | Plan | targeted deck-import reviewer | Data-loss risk, resolver, apply, uploads, negative tests | Found same `.dek` risk, resolver cardinality gaps, stale preview gaps, replace deletion ambiguity, commander duplicate risk, upload guard gaps, missing negative tests | Incorporated; broad rereview required |
| 2026-06-02 | Plan | rereviewer | Revised plan safety and prior finding closure | Found extensionless upload contradiction and weakened upload-negative-test wording | Incorporated; rereview required |
| 2026-06-02 | Plan | rereviewer | Upload-scope fix and implementation readiness | No remaining material blockers; previous upload findings resolved | Closed; no further material feedback |
| 2026-06-02 | Implementation | peer reviewer | Full implementation safety and plan conformance | Found destructive-apply child-row race and missing Companion downgrade warning | Incorporated; rereview required |
| 2026-06-02 | Implementation | rereviewer | Review-finding fixes | Confirmed child-table apply lock and Companion warning fixes; no material findings remain | Closed; no further material feedback |

## Work Ledger

| Date | Unit | Update | Evidence | Next Action |
| --- | --- | --- | --- | --- |
| 2026-06-02 | Plan | Created draft owner plan after repo and format discovery. | This document. | Run plan peer review. |
| 2026-06-02 | Plan | Revised plan after material broad and targeted review findings. | Review ledger and changed assumptions/tasks/validation. | Run broad rereview. |
| 2026-06-02 | Plan | Closed plan review loop and approved execution. | Rereview reported no material blockers. | Start M1.S1.T1. |
| 2026-06-02 | Implementation | Completed deck import/bulk edit implementation, review fixes, docs, and validation. | Focused suite: 77 tests, 0 failures. `mix precommit`: 502 tests, 0 failures. Implementation rereview: no material findings. | Handoff complete. |

## Execution Handoff

- Execution result: complete.
- Confidence and blockers: high confidence for text import; medium confidence
  for excluding CSV/structured `.dek` from the first slice; implementation start
  waits for broad rereview closeout.
- Preconditions to recheck: `git status --short`; existing dirty refresh/admin
  files must be preserved; no unrelated file should be reverted.
- Revision triggers: user requires CSV/structured `.dek` immediately; reviewer
  finds data-loss risk in apply modes; parser cannot support representative text
  fixtures.
- Work that must wait for approval: public API, CSV/structured `.dek`, exact
  print persistence, direct URL import, deploy/push/PR.
- Cheapest validation before coding: parser unit tests.
- Plan branches intentionally rejected: public API first, direct URL import
  first, fuzzy first-result resolution, `command_zone` deck-entry section,
  best-effort partial replace.
- Recommended branch/worktree: current branch is acceptable; do not commit unless
  requested.
- Plan update rule during execution: update task status/work ledger before and
  after each slice; record validation and review evidence before marking
  complete.
- Plan staleness rule: if deck schema, Commander storage, or catalog resolver
  shape changes before completion, mark affected milestones stale and rereview.
- Implementation peer-review gate: slice-level minimum, broad final review after
  all fixes.
- Handoff skill/tool: execute-execution-plan.
- Known blockers: none.
