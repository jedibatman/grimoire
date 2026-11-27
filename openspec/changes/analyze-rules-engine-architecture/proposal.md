## Why

The rules library (`src/backend/Grimoire.GameRules`, engine version `rules-engine-1`) plays about 113 hand-authored cards plus four narrow pattern families, a small slice of the roughly 31,000 Commander-legal cards in the committed catalog seed. The owner wants to know, before card coverage grows, whether the engine's architecture will scale toward all cards in all formats, and wants capability work ordered by the format staples it unlocks, starting with Commander. Open-source engines that already cover most cards should inform that answer as reference only, never as a dependency.

The library is small and pure enough that architectural course corrections are still cheap. A first read already shows where it will strain: effect behavior lives in one dispatch switch plus about ten parallel per-kind switches, there is no layer system, no replacement or prevention pipeline, triggers cover only a permanent's own entry, and every supported card is an exact-name table entry. Each new mechanic today touches many files, and some needed subsystems do not exist at all.

**Status: drafted 2026-11-25 on branch `plan/analyze-rules-engine-architecture`; plan review is recorded in design Plan Review Evidence.** The owner chose (2026-11-25) Commander only for the first ranked list, an analysis that stops at a decision record and a sequenced roadmap, and Scryfall's `edhrec_rank` from the committed seed as the staple measure only after it is shown to agree with EDHREC's own staple lists.

## What Changes

This change produces analysis, not engine code. It delivers, under `openspec/changes/analyze-rules-engine-architecture/analysis/`:

- **Engine assessment.** A repo-grounded, file-anchored assessment of the state model, stack and priority, turn structure, continuous effects and layers, replacement and prevention, triggers, mana, combat, zones, choices, the capability and support model, format and variant modeling, determinism, replay and engine versioning, the public surface, and performance, with measured performance baselines and a ranked list of strain points as coverage grows.
- **Open-source comparison.** A comparison matrix of Forge, XMage, Magarena, Cockatrice (rules and card modeling only), the public descriptions of MTG Arena's rules engine, and any research engine the survey finds, across layers, triggers, replacement effects, card scripting, format modeling, rules-coverage tracking, determinism, and licensing. Every license is recorded. No code, card script, or data file is copied, translated, or vendored, and no third-party library or tool becomes a dependency.
- **Staple-source validation.** A gate that tests both set agreement and rank correlation between the seed's `edhrec_rank` and EDHREC's published Commander staple lists before the rank is used. An agent reads four of EDHREC's public pages for the sample (top cards, commanders, lands, and mana rocks), with no scraping or data endpoint, and the sample never enters Git. If the rank fails the gate, the owner chooses what happens next.
- **Staple coverage method and first ranked list.** A reproducible method, computed by a committed script that refuses changed inputs, that pins its inputs, maps the top Commander staples to a closed taxonomy of engine capabilities, estimates effort on a fixed scale, and ranks capabilities by staples unlocked per unit of effort, with prerequisites respected. The first ranked list covers the top 300 Commander staples.
- **Target architecture and roadmap.** Recommended architecture changes, each sequenced as its own bounded OpenSpec change, with its prerequisites, engine-version effect, staples unlocked, and fit with `surface-card-interactions`, `close-commander-playtest-gaps`, and the playtester's determinism and replay.
- **Deck-playability milestones, tracking, and a learning loop.** Added by the owner on 2026-11-27. Four Commander precons, picked by how often their commanders are played, are mapped to capabilities so the roadmap can say when each becomes playable. The roadmap recommends how progress is tracked from the engine's own coverage report, and requires each follow-up to record estimated against actual effort and what it learned, with re-plan checkpoints that feed those results back.
- **Decision record 0005.** Drafted in the analysis; once the owner accepts it, written as `docs/decisions/0005-rules-engine-architecture-direction.md`, `Accepted` and `Not current` until the roadmap changes it depends on land, plus its row in `docs/decisions/decision-index.md`.

## Capabilities

### New Capabilities

- `rules-engine-analysis-contract`: transient. The deliverables, evidence, clean-room, data-terms, and write-scope rules this analysis must meet. It never enters main specs: the design declares the change transient, and it archives with `--skip-specs`.

### Modified Capabilities

<!-- None. No main capability's requirements change. -->

## Impact

- **Code, tests, schema, OpenAPI, stack, CI:** unchanged. No file under `src/`, `tests/`, `scripts/`, or `openspec/specs/` is edited, and no package manifest or lockfile changes.
- **Documentation:** a new decision record and one row in the decision index. The record links only main-spec requirements and, after archive, this change's archive; it names follow-up changes in plain text.
- **Data:** reads the committed seed bundle under `src/catalog-seed/mtg`, the EDHREC sample and the precon decklists read from the publisher's site (both kept in ignored files), and a coverage report generated in the disposable `grimoire-validate` Compose project. It never reads or writes `grimoire-app`.
- **Other changes:** none is edited. `surface-card-interactions` (active, plan only) and `close-commander-playtest-gaps` (in progress) are inputs whose landing may refresh parts of the assessment; the design states the rule.
- **Follow-up:** each roadmap item becomes its own proposed change after this one archives. None is created here.
