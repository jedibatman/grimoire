# Versioned MTG Rules Engine And Commander Simulation

Status: complete
Owner: Codex
Last updated: 2026-06-01

## Summary

Build a version-aware Magic: The Gathering rules engine for deterministic
simulations, with four-player Free-for-All Commander as the first supported
runtime target. The engine is library-first: stabilize pure Elixir APIs,
immutable snapshots, traces, and Commander validation before exposing UI or API
contracts.

Approval to implement was granted in chat on 2026-06-01. This owner plan is the
source of truth for execution, validation evidence, review evidence, and
remaining work.

## Source Policy

- Initial source: Magic Comprehensive Rules TXT, effective 2026-04-17:
  <https://media.wizards.com/2026/downloads/MagicCompRules%2020260417.txt>
- Supporting sources:
  - <https://magic.wizards.com/en/rules>
  - <https://magic.wizards.com/en/formats/commander>
  - <https://magic.wizards.com/en/banned-restricted-list>
  - <https://company.wizards.com/en/legal/fancontentpolicy>
- Do not commit or publicly display full official rules text.
- Ruleset ingestion may read an official URL or local ignored file.
- Persist provenance, digests, structural rule IDs/headings, parser status, and
  conformance coverage rather than redistributing verbatim rules text.
- Tests use synthetic fixtures unless they explicitly exercise a local ignored
  input path or Bypass-backed URL response.
- Legal/commercial review is required before storing or exposing full verbatim
  official rules text in durable shared environments.

## Public Interfaces And Data Contracts

- Pure engine boundary: `src/lib/grimoire/mtg/rules/`.
- The pure engine must not read Ecto schemas, Repo state, live catalog payloads,
  external URLs, or application config directly.
- Runtime API:
  - `new_game(snapshot_bundle, format, seats, seed)`
  - `view(game, viewer)`
  - `legal_actions(game, player, viewer)`
  - `apply_action(game, action)`
  - `advance_until_choice(game, opts)`
  - `replay(trace, snapshot_bundle)`
- Core contracts:
  - `RulesetManifest`
  - `BanlistSnapshot`
  - `BanlistEntry`
  - `CatalogCardSnapshot`
  - `CardCapability`
  - `CapabilityBundle`
  - `Format`
  - `DeckCommander`
  - `CommanderValidationReport`
- `deck_commanders` is the only deck-construction home for commander-designated
  cards. Do not add `command_zone` to `deck_entries`.
- Commander cards are not duplicated in `deck_entries`. Commander validation
  requires `mainboard quantity + commander count == 100`; setup places
  `deck_commanders` into command zones and builds each library from mainboard
  entries only.
- Banlist entries store normalized source names plus resolved Oracle/catalog card
  IDs when resolution succeeds. Validation prefers resolved IDs; unresolved or
  ambiguous entries produce readiness warnings/errors instead of unstable
  name-only decisions.
- No `/api/v1` simulation endpoint is added until a later contract-freeze
  milestone.

## Scope

### In Scope

- Versioned ruleset provenance and structural parsing.
- Versioned banlist snapshots and queryable entries.
- Normalized catalog snapshots and explicit card capability data.
- Commander commander-selection data, validation, setup, and deterministic
  simulation foundation.
- Browser deck-lab integration only after the library and scenario contracts are
  stable.

### Out Of Scope

- Full Oracle-text execution or NLP.
- Full continuous-effect layer system.
- General replacement/prevention ordering beyond the minimal Commander path.
- Copy effects, face-down cards, meld/merge, full MDFC/adventure/split behavior.
- Tournament shortcuts, loops, Planechase, Archenemy, Conspiracy, Vanguard,
  attractions, stickers, ante, Two-Headed Giant, and public simulation APIs.

## Plan Tree

- M0: Owner Plan And Gates
  - M0.T1: Create owner plan and preflight ledger.
- M1: Ruleset And Banlist Provenance
  - M1.T1: Add ruleset and banlist schemas/migrations.
  - M1.T2: Add ruleset parser and ingestion context.
  - M1.T3: Add banlist snapshot/entry context and resolution.
  - M1.T4: Add offline tests.
- M2: Card Snapshots And Capability Adapter
  - M2.T1: Add pure snapshot/capability structs.
  - M2.T2: Add catalog adapter outside the pure engine.
  - M2.T3: Add capability fixtures/tests.
- M3: Commander Construction
  - M3.T1: Add `deck_commanders` data model and context APIs.
  - M3.T2: Add Commander validation.
  - M3.T3: Add commander-selection UI.
- M4: Pure Kernel Foundation
  - M4.T1: Add game, player, object, zone, event, action, and trace structs.
  - M4.T2: Add deterministic shuffle/draw/zone movement/replay.
- M5: Casting, Priority, Stack, And SBA Framework
- M6: Commander Setup And Bookkeeping
- M7: Initial Card Capability Set
- M8: Combat And Commander Damage
- M9: Scenario Runner
- M10: Browser Integration
- M11: Hardening And Closeout

## Dependency And Concurrency Map

| Unit | Depends On | Parallelism | Write Scope |
| --- | --- | --- | --- |
| M0 | approval | serial | `docs/planning/mtg-rules-engine/` |
| M1 | M0 | serial shared contract | migrations, ruleset/banlist contexts, tests |
| M2 | M1 contracts | mostly serial | pure structs, catalog adapter, tests |
| M3 | M1-M2 | serial shared deck contract | deck schemas/context/UI/tests |
| M4 | M1-M2 | serial kernel contract | pure engine modules/tests |
| M5-M6 | M4 | serial shared runtime | pure engine modules/tests |
| M7-M9 | M4-M6 | limited parallel after contracts freeze | capabilities, scenarios, tests |
| M10 | M3-M9 | serial UI integration | LiveView, docs, tests |
| M11 | all | serial closeout | docs, validation, review |

Implementation subagents may only edit disjoint write scopes after the shared
interfaces for the active slice have frozen. Subagents remain required for
implementation peer review before marking milestones complete.

## Validation Matrix

| Requirement | Automated Command/Check | Environment/Data Needed | Expected Evidence | Status |
| --- | --- | --- | --- | --- |
| Ruleset parser/ingest | `mix test src/test/grimoire/mtg/rulesets_test.exs` | synthetic fixture, Bypass | local file, URL ingestion, and failed parser provenance pass; 2026-06-01: 3 tests pass as part of 8-test M1 suite | passed |
| Banlist snapshots | `mix test src/test/grimoire/mtg/banlists_test.exs` | synthetic fixture | resolved/unresolved/category/ambiguous cases, duplicate-version digesting, caller digest override rejection, and latest dated snapshot ordering pass; 2026-06-01: 5 tests pass as part of 8-test M1 suite | passed |
| Card snapshots/capabilities | `mix test src/test/grimoire/mtg/card_snapshot_adapter_test.exs` | catalog fixtures | basic lands become supported mana capabilities; commander-eligible legendary creatures, missing type lines, and unknown basic-land mana stay explicit unsupported states; 2026-06-01: 4 tests pass | passed |
| Commander data | `mix test src/test/grimoire/decks_test.exs` | database | `deck_commanders` context, commander/library separation, scoped helpers, generic-partner validation, named/conditional pair rejection, companion-only banlist handling, and Commander construction validation pass; 2026-06-01: 21 tests pass | passed |
| Commander browser selection | `mix test src/test/grimoire_web/live/deck_live_test.exs` | database/catalog fixtures | `/decks/:id` shows commander surface and explicit commander add/remove flow; 2026-06-01: 14 tests pass | passed |
| Engine kernel | `mix test src/test/grimoire/mtg/rules_test.exs` | synthetic snapshots | deterministic setup, hidden/public/omniscient views, commander zone objects, commander/library separation rejection, priority-guarded draw, stable legal-action ordering, snapshot-bound state hashes, replay digest checks, priority movement, stack LIFO resolution, living-player priority filtering, SBA loss marking, lost-player action rejection, Commander setup/bookkeeping, combat, commander damage, and mana-cost payment pass; 2026-06-01: 19 tests pass | passed |
| Priority/stack/SBA framework | `mix test src/test/grimoire/mtg/rules_test.exs` | synthetic snapshots | APNAP order, pass-priority progression, stack resolution to graveyard, fresh state hashes after priority/SBA mutations, living-player priority filtering and normalization, non-pass pass-streak reset, public stack visibility, lost-player action rejection, state-based action eventing, and mana payment primitives pass; 2026-06-01: included in 15-test M4-M6 suite | passed |
| Commander setup/bookkeeping | `mix test src/test/grimoire/mtg/rules_test.exs` | synthetic four-seat snapshots | four-seat and unique-player enforcement, unique commander designation IDs, deterministic opening hands, command-zone setup, Commander life, multiplayer first-draw flag, turn-order round-based mulligan declarations, free first multiplayer mulligan, mulligan floor before zero-card opening hands, mulligan/keep/bottom legal actions, setup-vs-priority enforcement, repeated bottom rejection, bottom-count validation, setup completion, state-hash freshness, lost-player setup rejection, commander tax, and commander-damage maps pass; 2026-06-01: included in 15-test M4-M6 suite | passed |
| Initial card capabilities | `mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs` | synthetic snapshots/catalog fixtures | exact opt-in capabilities for basic lands, Sol Ring, Arcane Signet, Grizzly Bears, Divination, Lightning Bolt, Murder, and Counterspell; incomplete multi-effect cards such as Swords to Plowshares remain unsupported; malformed exact-name snapshots remain unsupported; mana producer shape is normalized; 2026-06-01: 8 tests pass | passed |
| Combat/commander damage | `mix test src/test/grimoire/mtg/rules_test.exs` | synthetic four-seat battlefield fixtures | begin combat, declare attackers against players, required defender blocker declarations, unsupported multi-block rejection, self-attack rejection, stable attack order, simultaneous combat damage, lethal creature cleanup, player life loss, leaving-game cleanup, commander damage tracking, and 21-damage loss pass; 2026-06-01: included in 19-test M4-M8 suite | passed |
| Scenario runner | `mix test src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/mtg/rules_test.exs` | synthetic scenarios and snapshots | scripted fixed-seed runs, initial-state replay verification, state hashes, action-failure reporting, unsupported card IDs, missing card IDs, catalog-insufficient status, unsupported rule metadata, player summaries, and ruleset/banlist/catalog/capability versions pass; 2026-06-01: 22 tests pass | passed |
| UI integration | `mix test src/test/grimoire_web/live/deck_live_test.exs` | database/catalog fixtures | deck lab reflects Commander rules-engine readiness, catalog-insufficient states, unsupported-capability blockers, and unique repeated readiness IDs; 2026-06-01: 15 tests pass | passed |
| Full repo | `mix precommit` | local Postgres/assets | Credo found no issues and full test suite passed with 477 tests, 0 failures; 2026-06-01 | passed |
| Public docs | `mix docs` | docs dependencies | docs build succeeded after new public contracts; warnings remain for missing `docs/catalog-source-roadmap.md` references in README/architecture; 2026-06-01 | passed_with_warnings |

## Review Ledger

| Date | Unit | Reviewer Lane | Findings | Disposition | Rereview |
| --- | --- | --- | --- | --- | --- |
| 2026-06-01 | Plan | repo discovery | identified deck/catalog/deck-lab integration points | incorporated | n/a |
| 2026-06-01 | Plan | MTG architecture discovery | recommended pure engine, command-zone data boundary, milestone ordering | incorporated | n/a |
| 2026-06-01 | Plan | broad review | source policy, replay manifest, Commander validation, living ledger gaps | incorporated | yes |
| 2026-06-01 | Plan | Grimoire integration review | avoid Scryfall payload coupling, add `deck_commanders`, docs/test gates | incorporated | yes |
| 2026-06-01 | Plan | Commander architecture rereview | no further material architecture feedback | accepted | n/a |
| 2026-06-01 | Plan | broad rereview | banlist entries, mulligans/setup, catalog readiness gaps | incorporated | yes |
| 2026-06-01 | Plan | final content review | commander/library membership and banlist ID resolution ambiguity | incorporated | yes |
| 2026-06-01 | Plan | final confirmation | no remaining material content/spec issues | accepted | complete |
| 2026-06-01 | M1 | implementation review | banlist digest versioning, null-date ordering, invalid ruleset completion, stale ledger | incorporated | complete |
| 2026-06-01 | M1 | final targeted rereview | no further material M1 findings | accepted | complete |
| 2026-06-01 | M2 | implementation review | unsupported basic-land snapshots could become supported capabilities | incorporated | complete |
| 2026-06-01 | M2 | targeted rereview | no further material M2 findings | accepted | complete |
| 2026-06-01 | M3 | implementation review | two ordinary legendary creatures could pass as a pair; companion-only banlist entries were treated as full bans | incorporated | complete |
| 2026-06-01 | M3 | final confirmation rereview | no further material M3 findings | accepted | complete |
| 2026-06-01 | M4 | implementation review | replay provenance and commander/library separation blockers | incorporated | complete |
| 2026-06-01 | M4 | targeted rereview | player-scoped own-library visibility leak | incorporated | complete |
| 2026-06-01 | M4 | final targeted rereview | no further material M4 findings | accepted | complete |
| 2026-06-01 | M5 | implementation review | stale state hashes, lost-player priority, stale pass streaks, and public stack visibility gaps | incorporated | complete |
| 2026-06-01 | M5 | targeted rereview | SBA could strand priority on lost players and apply hand-built lost-player actions | incorporated | complete |
| 2026-06-01 | M5 | final targeted rereview | no remaining material M5 findings | accepted | complete |
| 2026-06-01 | M6 | implementation review | setup completion/hash freshness, duplicate bottom IDs, lost-player keep, and seat identity issues | incorporated | complete |
| 2026-06-01 | M6 | targeted rereview | setup-priority bypass, repeated bottoming, and duplicate commander designation IDs | incorporated | complete |
| 2026-06-01 | M6 | final rereviews | multiplayer mulligan declaration order, free first mulligan, and mulligan floor gaps | incorporated | complete |
| 2026-06-01 | M6 | final confirmation rereview | no remaining material M6 findings | accepted | complete |
| 2026-06-01 | M7 | implementation review | incomplete Swords support, inconsistent mana producer shapes, malformed exact-name upgrades | incorporated | complete |
| 2026-06-01 | M7 | targeted rereview | no remaining material M7 findings | accepted | complete |
| 2026-06-01 | M8 | implementation review | defender declarations, multi-blocks, player-loss cleanup, self-attacks, and combat order gaps | incorporated | complete |
| 2026-06-01 | M8 | targeted rereview | commander-damage loss could clean up combat before later simultaneous attackers resolved | incorporated | complete |
| 2026-06-01 | M8 | final targeted rereview | no remaining material M8 findings | accepted | complete |
| 2026-06-01 | M9 | implementation review | scenario readiness omitted missing seat cards and replay traces used final game state | incorporated | complete |
| 2026-06-01 | M9 | targeted rereview | no remaining material M9 findings | accepted | complete |
| 2026-06-01 | M10 | implementation review | duplicate readiness DOM IDs for repeated issue codes; validation ledger overclaimed unsupported-capability browser coverage | incorporated | complete |
| 2026-06-01 | M10 | targeted rereview | no remaining material M10 findings | accepted | complete |
| 2026-06-01 | M11 | broad implementation review | capability bundle not used by validation/runtime, `advance_until_choice/2` could reopen finished games, ruleset digest override still accepted, and some named contracts were missing | incorporated | complete |
| 2026-06-01 | M11 | targeted rereview | target-required authored capabilities were still reported as fully covered even though target selection/effect execution is deferred | incorporated | complete |
| 2026-06-01 | M11 | final targeted rereview | no remaining material implementation findings | accepted | complete |

## Work Ledger

| Date | Unit | Update | Evidence | Next Action |
| --- | --- | --- | --- | --- |
| 2026-06-01 | Preflight | Recorded dirty worktree from prior recognition cleanup and current branch `main` tracking `origin/main`; preserve unrelated cleanup changes. | `git status --short`, `git branch --show-current`, upstream check | Begin M1 |
| 2026-06-01 | M0.T1 | Created owner plan from approved proposal. | This document | Implement M1.T1 |
| 2026-06-01 | M1 | Started ruleset and banlist provenance implementation. | Added migrations, schemas, context, parser, and focused tests pending validation. | Run M1 tests |
| 2026-06-01 | M1 | Focused validation passed. | `mix test src/test/grimoire/mtg/rulesets_test.exs src/test/grimoire/mtg/banlists_test.exs`: 7 tests, 0 failures | Implementation rereview |
| 2026-06-01 | M1 | Implementation review found banlist version digest, null-date ordering, invalid ruleset status, and ledger gaps. | Subagent implementation review | Fix findings and rereview |
| 2026-06-01 | M1 | Fixed review findings and expanded tests. | Ruleset failed provenance, banlist source-version digest, `desc_nulls_last`, non-raising entry inserts, owner-plan validation entries | Rerun M1 tests and rereview |
| 2026-06-01 | M1 | Post-fix focused validation passed. | `mix test src/test/grimoire/mtg/rulesets_test.exs src/test/grimoire/mtg/banlists_test.exs`: 7 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M1 | Targeted rereview found caller digest override and stale post-fix ledger entry. | Subagent targeted rereview | Remove override, add regression test, update ledger |
| 2026-06-01 | M1 | Focused validation passed after caller digest override fix. | `mix test src/test/grimoire/mtg/rulesets_test.exs src/test/grimoire/mtg/banlists_test.exs`: 8 tests, 0 failures | Final targeted rereview |
| 2026-06-01 | M1 | Final targeted rereview passed. | Subagent reported no further material M1 findings. | Begin M2 |
| 2026-06-01 | M2 | Started card snapshot and capability adapter implementation. | Added pure snapshot/capability structs, catalog adapter, and focused tests pending validation. | Run M2 tests |
| 2026-06-01 | M2 | Focused validation passed. | `mix test src/test/grimoire/mtg/card_snapshot_adapter_test.exs`: 3 tests, 0 failures; combined M1+M2 MTG suite: 11 tests, 0 failures | Implementation review |
| 2026-06-01 | M2 | Implementation review found unsupported-state leak for basic lands with unknown mana production. | Subagent implementation review | Fix capability bundle and add regression |
| 2026-06-01 | M2 | Fixed unsupported-state leak and reran focused validation. | `mix test src/test/grimoire/mtg/card_snapshot_adapter_test.exs src/test/grimoire/mtg/rulesets_test.exs src/test/grimoire/mtg/banlists_test.exs`: 12 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M2 | Targeted rereview passed. | Subagent reported no further material M2 findings. | Begin M3 |
| 2026-06-01 | M3 | Implemented Commander construction data and validation. | Added `deck_commanders`, `CommanderValidationReport`, context APIs, deck-page commander selection, and tests. | Focused validation |
| 2026-06-01 | M3 | Focused validation passed. | `mix test src/test/grimoire/decks_test.exs src/test/grimoire_web/live/deck_live_test.exs`: 30 tests, 0 failures; combined M1-M3 targeted suite: 42 tests, 0 failures | Implementation review |
| 2026-06-01 | M3 | Implementation review found pair legality and companion-only banlist issues. | Subagent implementation review | Fix findings and rerun tests |
| 2026-06-01 | M3 | Fixed pair-role validation and companion-only banlist handling. | `mix test src/test/grimoire/decks_test.exs`: 19 tests, 0 failures; combined M1-M3 targeted suite: 45 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M3 | Targeted rereview found pair validation still trusted stored roles without card text support. | Subagent targeted rereview | Require pair-enabling Oracle text and add regression |
| 2026-06-01 | M3 | Fixed pair role/text validation and reran tests. | `mix test src/test/grimoire/decks_test.exs`: 20 tests, 0 failures; combined M1-M3 targeted suite: 46 tests, 0 failures | Final targeted rereview |
| 2026-06-01 | M3 | Final targeted rereview found named/conditional pair mechanics still needed compatibility modeling. | Subagent final targeted rereview | Restrict M3 two-commander support to generic Partner and reject narrower mechanics |
| 2026-06-01 | M3 | Made pair validation conservative and reran tests. | `mix test src/test/grimoire/decks_test.exs`: 21 tests, 0 failures; combined M1-M3 targeted suite: 47 tests, 0 failures | Final confirmation rereview |
| 2026-06-01 | M3 | Final confirmation found generic Partner matching was too narrow for reminder text. | Subagent final confirmation | Accept `Partner` lines with reminder text while rejecting `Partner with` |
| 2026-06-01 | M3 | Fixed generic Partner reminder-text matching and reran targeted suite. | Combined M1-M3 targeted suite: 47 tests, 0 failures | Final confirmation rereview |
| 2026-06-01 | M3 | Final M3 confirmation rereview passed. | Subagent reported no further material M3 findings. | Begin M4 |
| 2026-06-01 | M4 | Implemented pure kernel foundation. | Added deterministic game/player/object/action/event/replay structs, public/player/omniscient views, commander-zone objects, state hashes, draw/pass actions, and replay. | Focused validation |
| 2026-06-01 | M4 | Focused validation passed. | `mix test src/test/grimoire/mtg/rules_test.exs`: 4 tests, 0 failures | Implementation review |
| 2026-06-01 | M4 | Implementation review found replay provenance and commander/library separation blockers. | Subagent implementation review | Bind replay to snapshot digest, reject Commander overlap, add regressions |
| 2026-06-01 | M4 | Fixed review findings and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 5 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M4 | Targeted rereview found player-scoped views still exposed own library order. | Subagent targeted rereview | Hide own library order while keeping own hand visible |
| 2026-06-01 | M4 | Fixed player-scoped hidden-zone view and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 5 tests, 0 failures | Final targeted rereview |
| 2026-06-01 | M4 | Final targeted rereview passed. | Subagent reported no remaining material M4 blockers; reran focused validation with 5 tests, 0 failures | Begin M5 |
| 2026-06-01 | M5 | Implemented priority, stack, SBA, and mana-payment framework. | Added `ManaPool`, `Cost`, `StackItem`, pass-priority progression, explicit cast-to-stack for castable snapshot objects, LIFO stack resolution, APNAP order, and zero-life SBA marking. | Focused validation |
| 2026-06-01 | M5 | Focused validation passed. | `mix test src/test/grimoire/mtg/rules_test.exs`: 8 tests, 0 failures | Implementation review |
| 2026-06-01 | M5 | Implementation review found stale state hashes, lost-player priority participation, stale pass streaks after non-pass actions, and public stack visibility gaps. | Subagent implementation review | Fix findings and add regressions |
| 2026-06-01 | M5 | Fixed review findings and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 9 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M5 | Targeted rereview found SBA could strand priority on a lost player and apply hand-built lost-player actions. | Subagent targeted rereview | Normalize priority after SBA and reject lost-player action application |
| 2026-06-01 | M5 | Fixed lost-player normalization and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 10 tests, 0 failures | Final targeted rereview |
| 2026-06-01 | M5 | Final targeted rereview passed. | Subagent reported no remaining material M5 blockers; reran focused validation with 10 tests, 0 failures | Begin M6 |
| 2026-06-01 | M6 | Implemented Commander setup and bookkeeping. | Added four-seat validation, deterministic opening hands, mulligan/keep/bottom setup choices, command-zone tax map, commander-damage map, multiplayer first-draw flag, and legal setup actions. | Focused validation |
| 2026-06-01 | M6 | Focused validation passed. | `mix test src/test/grimoire/mtg/rules_test.exs`: 12 tests, 0 failures | Implementation review |
| 2026-06-01 | M6 | Implementation review found setup completion/hash freshness, duplicate bottom IDs, lost-player keep actions, and duplicate/implicit seat identity issues. | Subagent implementation review | Fix findings and add regressions |
| 2026-06-01 | M6 | Fixed review findings and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 14 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M6 | Targeted rereview found priority-action bypass during setup, repeat bottoming, and duplicate commander designation ID gaps. | Subagent targeted rereview | Enforce setup phase in priority actions, reject repeated bottoming, reject duplicate commander designations |
| 2026-06-01 | M6 | Fixed targeted rereview findings and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 14 tests, 0 failures | Final targeted rereview |
| 2026-06-01 | M6 | Final targeted rereview found Commander mulligan semantics still counted the first multiplayer mulligan and lacked declaration rounds. | Subagent final targeted rereview against CR 103.5/103.5c | Implement round-based declarations, simultaneous mulligan application, free first Commander mulligan, and counted bottom obligations |
| 2026-06-01 | M6 | Fixed Commander mulligan semantics and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 14 tests, 0 failures | Final confirmation rereview |
| 2026-06-01 | M6 | Final confirmation rereview found setup declarations were not turn-order constrained and mulligans could exceed the zero-card floor. | Subagent final confirmation rereview | Enforce setup declarer order and omit/reject mulligans when the next one would produce a zero-card hand |
| 2026-06-01 | M6 | Fixed setup order and mulligan floor; reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 15 tests, 0 failures | Final confirmation rereview |
| 2026-06-01 | M6 | Final M6 confirmation rereview passed. | Subagent reported no remaining material M6 blockers after 15-test focused validation. | Begin M7 |
| 2026-06-01 | M7 | Implemented initial explicit card capability set. | Added opt-in hand-authored capabilities for simple mana rocks, vanilla creature characteristics, draw, damage, destroy, exile, and counterspell effects while keeping unknown cards unsupported. | Focused validation |
| 2026-06-01 | M7 | Focused validation passed. | `mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs`: 7 tests, 0 failures | Implementation review |
| 2026-06-01 | M7 | Implementation review found incomplete Swords support, inconsistent mana producer shapes, and malformed exact-name snapshot upgrades. | Subagent implementation review | Keep Swords unsupported, normalize mana producer shape, gate exact-name support to structurally authored snapshots |
| 2026-06-01 | M7 | Fixed review findings and reran focused validation. | `mix test src/test/grimoire/mtg/capability_bundle_test.exs src/test/grimoire/mtg/card_snapshot_adapter_test.exs`: 8 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M7 | Targeted rereview passed. | Subagent reran focused validation with 8 tests, 0 failures and reported no remaining material M7 blockers. | Begin M8 |
| 2026-06-01 | M8 | Implemented combat and commander damage framework. | Added combat state, battlefield fixture support, begin combat, attacker/blocker declarations, simple combat damage, lethal creature cleanup, commander damage tracking, and 21-damage loss. | Focused validation |
| 2026-06-01 | M8 | Focused validation passed. | `mix test src/test/grimoire/mtg/rules_test.exs`: 17 tests, 0 failures | Implementation review |
| 2026-06-01 | M8 | Implementation review found missing defender declaration tracking, unsupported multi-block acceptance, noncentralized player loss/cleanup, self-attacks, and map-dependent combat damage order. | Subagent implementation review | Track required/declared blockers, reject self-attacks and multi-blocks, centralize loss cleanup, use stable attack order |
| 2026-06-01 | M8 | Fixed review findings and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 18 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M8 | Targeted rereview found commander-damage loss during the damage batch could clean up combat before later simultaneous attackers resolved. | Subagent targeted rereview | Delay commander-damage losses until after the simultaneous combat-damage batch |
| 2026-06-01 | M8 | Fixed simultaneous commander-damage loss handling and reran focused validation. | `mix test src/test/grimoire/mtg/rules_test.exs`: 19 tests, 0 failures | Final targeted rereview |
| 2026-06-01 | M8 | Final targeted rereview passed. | Subagent reran focused validation with 19 tests, 0 failures and confirmed the prior reproduction no longer crashes. | Begin M9 |
| 2026-06-01 | M9 | Implemented deterministic scenario runner. | Added pure `Scenario` runner with scripted policies, action failure reporting, replay verification, version reporting, unsupported card reporting, and player summaries. | Focused validation |
| 2026-06-01 | M9 | Focused validation passed. | `mix test src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/mtg/rules_test.exs`: 22 tests, 0 failures | Implementation review |
| 2026-06-01 | M9 | Implementation review found scenario readiness could omit missing seat cards and replay traces were anchored to final game state. | Subagent implementation review | Derive unsupported/missing IDs from actual seats, report catalog insufficiency, anchor replay to initial game |
| 2026-06-01 | M9 | Fixed review findings and reran focused validation. | `mix test src/test/grimoire/mtg/scenario_test.exs src/test/grimoire/mtg/rules_test.exs`: 22 tests, 0 failures | Targeted rereview |
| 2026-06-01 | M9 | Targeted rereview passed. | Subagent reran focused validation with 22 tests, 0 failures and reported no remaining material M9 blockers. | Begin M10 |
| 2026-06-01 | M10 | Started authenticated deck-lab integration. | Current preflight: branch `main` tracking `origin/main`; dirty worktree includes prior recognition-removal work and M1-M9 rules-engine files, so edits stay scoped to deck lab, docs, tests, and this plan. | Implement readiness surface |
| 2026-06-01 | M10 | Implemented authenticated rules-engine readiness surface. | `/decks/:id` now reports Commander readiness from validation errors plus catalog, banlist, and capability blockers; bounded composition heuristics remain separate; README and architecture docs updated; no `/api/v1` endpoint added. | Implementation review |
| 2026-06-01 | M10 | Focused and combined validation passed. | `mix test src/test/grimoire_web/live/deck_live_test.exs`: 14 tests, 0 failures; combined M1-M10 targeted suite: 73 tests, 0 failures. | Await M10 peer review |
| 2026-06-01 | M10 | Fixed M10 review findings. | Readiness reasons now include unique per-code occurrence DOM IDs; added LiveView regression for three unsupported card capability blockers; `mix test src/test/grimoire_web/live/deck_live_test.exs`: 15 tests, 0 failures; combined M1-M10 targeted suite: 74 tests, 0 failures. | Targeted rereview |
| 2026-06-01 | M10 | Targeted rereview passed. | Subagent reported no remaining material M10 findings after verifying unique readiness IDs, unsupported-capability browser coverage, and owner-plan validation wording. | Begin M11 |
| 2026-06-01 | M11 | Started hardening and closeout. | Required gates: `mix precommit`, `mix docs`, final broad implementation review, owner-plan closeout evidence. | Run broad validation |
| 2026-06-01 | M11 | Broad validation passed after lint cleanup. | First `mix precommit` run exposed Credo findings in the new MTG engine modules and one non-reproducing full-suite test failure; lint was fixed, the failing controller test passed in isolation, the full suite passed with the same seed, and rerun `mix precommit` passed with Credo clean and 469 tests, 0 failures. | Run docs |
| 2026-06-01 | M11 | Documentation build completed. | `mix docs` exited 0 and generated docs; warnings remain for missing `docs/catalog-source-roadmap.md` references in README/architecture. | Final broad implementation review |
| 2026-06-01 | M11 | Fixed broad review findings. | Added engine-facing `Format`, `RulesetManifest`, and `DeckCommander` contracts; wired `Format` into `new_game/4`; made ruleset source digests authoritative; kept finished games finished in `advance_until_choice/2`; wired `CapabilityBundle` into Commander validation/readiness and runtime object metadata; no-target `draw_cards` capability effects resolve through the stack. Focused suite passed with 81 tests, 0 failures. | Rerun broad gates and targeted rereview |
| 2026-06-01 | M11 | Broad gates passed after final-review fixes. | `mix precommit`: Credo clean and 476 tests, 0 failures; `mix docs`: exited 0 with existing missing `docs/catalog-source-roadmap.md` reference warnings. | Targeted rereview |
| 2026-06-01 | M11 | Fixed targeted capability rereview finding. | Target-required authored effects now remain explicit but unsupported with `:target_selection_not_modeled`; Commander validation/readiness warns for those cards while covered no-target capabilities remain covered. Focused suite passed with 63 tests, 0 failures. | Rerun broad gates and targeted rereview |
| 2026-06-01 | M11 | Broad gates passed after targeted capability fix. | `mix precommit`: Credo clean and 477 tests, 0 failures; `mix docs`: exited 0 with existing missing `docs/catalog-source-roadmap.md` reference warnings. | Final targeted rereview |
| 2026-06-01 | M11 | Final targeted rereview passed and plan closed. | Subagent reported no remaining material findings after verifying target-required capabilities remain unsupported/readiness-warning until target selection is modeled. | Complete |

## Rule-Conformance Ledger

| Area | Source Anchor | Implementation Coverage | Status |
| --- | --- | --- | --- |
| Commander construction | Commander format page and CR Commander section | deck size, command-zone setup, color identity, singleton, banlist readiness | pending |
| Game setup | Comprehensive Rules setup sections | four-player Commander seating, starting player, opening hands, command zones, London-mulligan bookkeeping, multiplayer first-draw flag | partial |
| Priority/stack | Comprehensive Rules timing and priority sections | pass loop, stable legal actions, stack LIFO framework | partial |
| State-based actions | Comprehensive Rules state-based action sections | zero-life player-loss framework; lethal damage and Commander zone-return hooks pending | partial |
| Combat | Comprehensive Rules combat sections | attacking multiple players, blockers, simple combat damage, lethal creature cleanup, player life loss, commander combat damage and 21-damage loss | partial |

## Assumptions

- Scryfall remains the current metadata provider, but the engine consumes
  normalized snapshots and capabilities.
- The first rules source is the official 2026-04-17 Comprehensive Rules TXT.
- Commander banlist data is versioned separately from Comprehensive Rules data.
- Real Commander simulation requires a full `default_cards` snapshot or curated
  Commander-capable fixtures.
- Unsupported behavior is explicit and blocking or warning-level by contract; it
  is never silently approximated as vanilla behavior.

## Execution Handoff

- First executable implementation task: M1.T1, add ruleset and banlist
  persistence plus minimal schema structs.
- Preconditions to recheck: dirty worktree status and any changes to deck or
  catalog schemas.
- Plan update rule: update this document before marking any task complete and
  after every validation or implementation review result.
- Implementation peer-review gate: at least one subagent review per completed
  milestone or coupled slice.
