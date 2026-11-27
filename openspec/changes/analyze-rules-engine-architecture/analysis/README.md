# Rules Engine Architecture Analysis

TL;DR: the evidence for the `analyze-rules-engine-architecture` change. Each deliverable below is owned by one track (design Decision 12). Pinned inputs and digests live in `inputs.json`.

## Deliverables

| ID | Deliverable | File | Track |
| --- | --- | --- | --- |
| D0 | Index, pinned commits, and input digests | `README.md`, `inputs.json` | Orchestrator |
| D1 | Engine assessment | `engine-assessment.md` | A |
| D2 | Capability taxonomy with efforts and prerequisites | `capability-taxonomy.json` | A drafts, D finalizes |
| D3 | Open-source comparison matrix | `open-source-comparison.md` | B |
| D4 | Staple-source validation | `staple-source-validation.md` | C |
| D5 | Staple-to-capability mapping | `staple-capability-map.json` | D |
| D6 | Analysis script | `tools/staple-coverage.mjs` | C, then D, then F |
| D7 | Support extract, ranked list, and method | `staple-support.json`, `staple-coverage.json`, `staple-coverage.md` | D |
| D8 | Target architecture and roadmap | `target-architecture.md` | E |
| D9 | Decision record draft | `decision-record-draft.md` | E |
| D10 | Milestone decks, deck support, deck mapping, and deck milestones | `milestone-decks.json`, `deck-support.json`, `deck-capability-map.json`, `deck-milestones.json`, `deck-milestones.md` | F |

Repository files are cited as code-formatted paths, not links, so citations survive the move into the archive.

## Baseline

- **Pinned commit:** `3909d30e`, this branch after the owner-approved merge of the refreshed catalog seed (task 4.7), recorded in full in `inputs.json`. The engine assessment was written at `22d9675d` on the integration branch `migrate/bootstrap-slice-4`; the rules library and its tests are identical at both commits.
- **Engine contract at the pin:** `rules-engine-2`, hash format `canonical-json-sha256-v1`, shuffle `sha256-rank-v1`, capability schema `capability-schema-1`.
- **Seed:** `src/catalog-seed/mtg/default_cards_seed.json.gz`, Scryfall `default_cards` updated 2026-11-27 by the `refresh-catalog-seed` change; it replaced the 2026-06-01 seed of the first gate run. Both digests are in `inputs.json`.

## Related Changes At The Pin

| Change | State at `22d9675d` | Tip |
| --- | --- | --- |
| `close-commander-playtest-gaps` | Merged (`34d962b0`) and archived with spec sync (`f61feb56`); it introduced `rules-engine-2`, the commander command-zone choice, and AI combat | `f61feb56` |
| `surface-card-interactions` | Active, plan only, not merged into the library | `plan/surface-card-interactions` at `6f0d246e` |

## Refresh Rule

If `surface-card-interactions` merges into the integration branch before lane R1 (task 3.6), the orchestrator merges the integration branch into `plan/analyze-rules-engine-architecture`, track A re-reads the sections it touches (events, causes, engine version), and both commits are recorded here and in `inputs.json`. Merges after R1 are noted in `target-architecture.md` as known deltas.
