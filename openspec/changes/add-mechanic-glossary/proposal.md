## Why

The owner wants to study Magic's mechanics inside Grimoire. For each keyword ability and keyword action, the app should show:
- its name and rule numbers;
- the official rule text;
- what the rules engine supports;
- how many catalog cards it covers;
- example cards, with a link into catalog browse filtered to that mechanic.

Today the app has no such view, and decision record 0002 forbids storing or showing rule text at all.

On 2026-12-01 the owner accepted showing the Comprehensive Rules text in this personal, non-commercial app with a private repository ("we should be safe so long as we aren't trying to monetize that information"). Decision record 0006 records that decision and its conditions:
- only `rules-ingest` loads the text, from the owner's hand-downloaded, Git-ignored file;
- the text is never committed;
- tests use synthetic text;
- no agent or CI job fetches from Wizards' sites;
- only signed-in users see it, in the browser.

**Status: drafted 2026-12-01; reconciled with 4a and `report-engine-coverage` (both archived 2026-12-02), plan review rerun, and checkpoint 3 run, all recorded in the design. The Repository Owner approved the plan and checkpoint 3 on 2026-12-02.** Roadmap order (4a design Decision 13) is:

1. `switch-bundles-to-compiled-cards` (4a), archived 2026-12-02;
2. `report-engine-coverage`, archived 2026-12-02;
3. this change, which carries checkpoint 3;
4. then 4b, 5, and 5a.

**Sequencing note (2026-12-01):** `add-collection-import` ran at the same time as the rules-engine changes, with ownership split by file, and archived on 2026-12-02 as `archive/2026-12-02-add-collection-import`. Its design Decision 15 records the files it owned and the shared files where each change added only its own lines. Merge `main` into this change's branches, never rebase, and regenerate generated contracts rather than merging them by hand.

`report-engine-coverage`'s support data supplies the glossary's engine status and coverage counts (design Decision 7). Plan review is recorded in the design.

## What Changes

- **Checkpoint 3.** This is task group 2. It ran on 2026-12-02, before plan approval at the orchestrator's request, so the owner approves the plan and the checkpoint together. It records 4a's and `report-engine-coverage`'s actuals, rescales the remaining structural estimates, reruns `rank` and `deck`, and records the order of later follow-ups (design Decision 17 and the Re-Plan Checkpoint section).
- **Rule text storage and the table-of-contents fix.** `rules-ingest --file` stores each numbered rule's text, continuation lines, and examples in a new `mtg_rule_texts` table; `--url` stores structure only. A new `rules_text` shape and `migrate` step create it, so no existing table changes. The structure parser becomes `structural-v2` and skips the rules file's table of contents, so each rule is stored from its body line instead of its contents line. The owner can re-ingest the same local file to fill in text. Nothing logs or prints rule bodies or examples.
- **Mechanics derived from the edition.** There is no committed mechanic registry. Every keyword rule of the loaded edition is a mechanic, with an identifier from its name. Its capabilities come from 4a's keyword table and the taxonomy's rule anchors. The only committed glossary data is a small table mapping catalog keyword forms, such as landwalk variants, to mechanic names; it holds no rule numbers or text. Ability words are out. A default-run test checks the alias table, and an explicit owner-run check compares it and the keyword table with a local edition.
- **Glossary read model.** Pure functions in the rules library:
  - derive mechanics and their rule subtrees;
  - derive an engine status from capability presence;
  - match keywords across sources by lowercasing both sides with `ToLowerInvariant`, as the Oracle compiler does, and comparing ordinally;
  - search names, keywords, rule numbers, and rule text.

  Every part degrades on its own: no edition, an edition stored without text, coverage data unavailable, or no catalog.
- **Routes, browser only.** `GET /app-api/rules/mtg/mechanics` and `/{id}`, under the session policy, served from the `Playtesting` feature, which owns the rule tables. Nothing under `/api/v1` serves rule text; bearer exposure is a non-goal.
- **Catalog keyword filter and contract.**
  - Catalog search accepts `keywords[]`: any-match, exact, case-insensitive.
  - The `Catalog` feature publishes a mechanic support contract with capability presence, per-mechanic coverage counts from `report-engine-coverage`'s support data, and example cards.
  - The dependency stays one-way, from `Playtesting` to `Catalog`.
- **Frontend.** A lazy `glossary` feature at `/glossary` and `/glossary/:id`, linked from the header for every signed-in user. It has URL-held search, accessible states, and a phone-width layout, and links into the catalog list with "Keyword" chips.
- **Decision records.** New record 0006, accepted and not current. Record 0002 stays current until this change archives, then becomes superseded by 0006 in the archive commit. The provenance requirement keeps its name. Record 0005 is left to 5a.

## Capabilities

### New Capabilities

<!-- None. The glossary extends the existing rules, API, catalog, platform, and frontend capabilities. -->

### Modified Capabilities

- `mtg-rules-capabilities`:
  - rewrites the provenance requirement's body, keeping its name, to allow rule text stored from a local file and shown only on browser-session routes, and to name what may be committed;
  - rule text storage and the table-of-contents skip in `rules-ingest`;
  - the alias table and its drift check;
  - the glossary read model.
- `modern-dotnet-platform`:
  - the `rules_text` shape and its grants;
  - the glossary browser operations in `Playtesting`;
  - the Catalog mechanic support contract.
- `public-api`: `keywords[]` on catalog search.
- `catalog-management`: the keyword filter.
- `vue-frontend-application`: the glossary experience, "Keyword" chips on the catalog list, and the `glossary` bundle budget.
- `delivery-and-operability`: the playtest diagnostics block names the rules text shape step's events.

## Impact

- **Rules library:**
  - `src/backend/Grimoire.GameRules/Provenance/RulesetStructureParser.cs` gains text, examples, the table-of-contents skip, and `structural-v2`;
  - a new `Glossary/` folder holds the alias table and read model;
  - `PublicSurface.txt` grows.
- **Server:**
  - `Playtesting` gains the rules text shape, manifest, step, ingest writes, glossary read service, and browser routes;
  - `Catalog` gains the keyword filter and the mechanic support contract;
  - `MigrationStepOrder` gains `RulesTextShape = 950`;
  - the application OpenAPI document gains two operations, and the public document gains only `keywords[]` on catalog search.
- **Frontend:** `src/frontend/src/features/glossary`, the header link, the catalog list's keyword chips, the generated schema, the adapter, the boundaries script, and the bundle budget check.
- **Data:** one new table on every database the next `migrate` touches. The owner's `grimoire-app` database gets it from `migrate` with no change to existing rows. Rule text appears there only after the owner re-ingests the local rules file, which is the owner's step.
- **Roadmap data:** checkpoint 3 may commit `rank` and `deck` inputs, pins, and outputs under `scripts/rules-coverage/data/`, if it finds a mapping correction.
- **Tests:** synthetic rules fixtures only, under `tests/Fixtures/`.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, `scripts/rules-coverage/README.md`, and decision records 0002 and 0006.
- **Depends on:**
  - `switch-bundles-to-compiled-cards` (4a): the keyword table's capability lists.
  - `report-engine-coverage`: the embedded taxonomy and per-card support snapshot, reached through the new Catalog contract (design Decision 7). Both changes modify "Catalog Read Feature", so this delta carries that change's drafted text and is checked against its synced text before apply.
