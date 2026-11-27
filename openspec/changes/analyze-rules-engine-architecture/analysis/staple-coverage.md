# Staple Coverage Ranking

TL;DR: the engine supports 46 of the top 300 Commander staples today (V2, refreshed seed). Another 36 need only per-card authoring, so 82 are reachable with no new engine work. Unlocking all 300 takes 372 effort points across 57 ranked steps. The first 100 staples cost 17 points, 200 cost 176, and the last 20 cost 85. Counting prerequisites, pending player decisions block 134 staples, object identity 113, closed events with causes 111, and the trigger system 100. Two sensitivity runs keep the same opening steps. Doubling every framework's effort raises the total to 488.

## Method

- **Staple list.** The accepted variant V2 (design Decision 5, task 4.7) applied to the 2026-11-27 seed: the top 260 nonland cards and the top 40 nonbasic lands. `tools/staple-coverage.mjs extract` writes the list, with each card's support status and classifier codes, to `staple-support.json`.
- **Support today.** Taken from the commander-catalog coverage report generated in `grimoire-validate` (task 6.1). It supports 704 of 32,643 Commander-legal cards, including 46 of the 300 staples. "Supported" is the engine's own status. It does not include the command-zone choice for removal that hits a commander, which the engine defers today, so a supported removal spell still counts as supported.
- **Mapping.** `staple-capability-map.json` (D5) lists, for every unsupported staple, the capabilities from `capability-taxonomy.json` (D2) that its full printed behavior needs in Commander. Three mappers took 100 cards each. A reconciler then applied one rule set to all 300:
  - removal or counters that can hit a commander need the any-cause command-zone choice;
  - a target kind outside today's fixed set needs the target model;
  - "each opponent" scopes get their own small capability;
  - a card that only reacts to an event does not need the capability that causes it;
  - reflexive triggers belong to the trigger system;
  - planeswalkers are needed only for planeswalker cards, damage to planeswalkers, and loyalty;
  - a controller's own payment while a spell or ability resolves needs `resolution-payments`;
  - a sacrifice of the player's own choice made as an effect needs `edicts`.

  Every judgment call has a note in Grimoire's own words. No Oracle text is stored.
- **Canonical form.** Each staple lists only the absent capabilities it uses directly, leaving out any capability that another listed one already needs. A capability-ready card lists nothing. `rank` refuses a map that breaks this form, so two mappers cannot disagree only by convention.
- **Ranking.** The ranking is greedy, as design Decision 8 sets out. A candidate is the prerequisite closure of one absent capability, or of one blocked staple's whole requirement set. Its cost is the summed effort of the members not yet done. Its gain is the number of staples it newly unlocks. The highest gain per cost wins; ties go to the lower cost, then to the first sorted member list.
- **Reproducibility.** `rank` reads only committed files. It checks the SHA-256 of the seed, the seed manifest, the support extract, D2, and D5 against `inputs.json`. It checks that the support extract came from the recorded coverage report, that D5 covers exactly the staple list, and that D2's prerequisites have no cycle. It refuses if any check fails. Two runs gave byte-identical output (`staple-coverage.json`).

## Today

| Group | Staples |
| --- | --- |
| Supported | 46 |
| Capability-ready, needing only per-card authoring | 36 |
| Blocked on at least one absent capability | 218 |
| **Total** | 300 |

Most of the capability-ready staples are mana sources: the unsupported Talismans, mana creatures, Farseek, Rampant Growth, Mind Stone, Commander's Sphere, and 18 lands (battle lands, check lands, tri-lands, pain lands, and the Triomes). Opt is the exception. Each still needs a hand-written definition under the current model. That is the per-card authoring cost of design Decision 8, which area 10 of the target architecture addresses.

## Most-Needed Absent Capabilities

The table lists every capability needed by at least 17 staples; two tie at 17. Each count is the number of staples whose requirements, including all unmet prerequisites, contain the capability. Frameworks lead because many mechanics depend on them.

| Capability | Kind | Effort | Staples that need it |
| --- | --- | --- | --- |
| `pending-decisions` | framework | 8 | 134 |
| `object-identity` | framework | 8 | 113 |
| `closed-events-with-causes` | framework | 8 | 111 |
| `trigger-system` | framework | 13 | 100 |
| `characteristic-model` | framework | 8 | 99 |
| `layer-system` | framework | 13 | 65 |
| `target-model` | framework | 8 | 64 |
| `commander-zone-choice-any-cause` | mechanic | 2 | 54 |
| `cost-model` | framework | 8 | 45 |
| `turn-structure` | framework | 8 | 39 |
| `tokens` | mechanic | 5 | 33 |
| `alternative-and-additional-costs` | mechanic | 5 | 28 |
| `computed-amounts` | mechanic | 3 | 28 |
| `counters` | mechanic | 8 | 25 |
| `life-gain-and-loss-effects` | mechanic | 2 | 23 |
| `general-activated-abilities` | mechanic | 3 | 17 |
| `until-end-of-turn-effects` | mechanic | 2 | 17 |

## Unweighted Ranking

Steps in order. Members are the capabilities a step adds, including unmet prerequisites. Cost is their effort. Unlocked counts the staples the step completes, and the last column is the running total out of 300.

| Step | Members | Cost | Cumulative cost | Unlocked | Staples covered |
| --- | --- | --- | --- | --- | --- |
| 1 | `tutor-to-hand` | 2 | 2 | 4 | 86 |
| 2 | `enters-tapped-permanents` | 1 | 3 | 1 | 87 |
| 3 | `life-gain-and-loss-effects` | 2 | 5 | 2 | 89 |
| 4 | `cant-be-countered`, `commander-zone-choice-any-cause`, `target-model` | 12 | 17 | 13 | 102 |
| 5 | `general-sweepers`, `modal-spells` | 5 | 22 | 4 | 106 |
| 6 | `alternative-and-additional-costs`, `cost-model`, `sacrifice-outlets` | 15 | 37 | 12 | 118 |
| 7 | `attack-taxes` | 3 | 40 | 2 | 120 |
| 8 | `graveyard-recursion` | 3 | 43 | 2 | 122 |
| 9 | `library-placement`, `pending-decisions` | 11 | 54 | 8 | 130 |
| 10 | `library-manipulation` | 3 | 57 | 2 | 132 |
| 11 | `characteristic-model`, `closed-events-with-causes`, `leaves-battlefield-triggers`, `object-identity`, `sacrifice-self-mana-cost`, `tokens`, `trigger-system` | 47 | 104 | 29 | 161 |
| 12 | `player-group-scopes` | 1 | 105 | 1 | 162 |
| 13 | `deathtouch` | 2 | 107 | 2 | 164 |
| 14 | `extra-land-drops` | 2 | 109 | 2 | 166 |
| 15 | `general-activated-abilities` | 3 | 112 | 3 | 169 |
| 16 | `discard-effects` | 2 | 114 | 2 | 171 |
| 17 | `computed-amounts`, `general-cost-reduction` | 6 | 120 | 6 | 177 |
| 18 | `mana-from-effects` | 2 | 122 | 2 | 179 |
| 19 | `unless-pays-choices` | 3 | 125 | 3 | 182 |
| 20 | `edicts`, `multi-target` | 5 | 130 | 3 | 185 |
| 21 | `phase-and-step-triggers`, `tap-untap-effects`, `turn-structure` | 12 | 142 | 7 | 192 |
| 22 | `cast-during-resolution`, `x-costs` | 7 | 149 | 4 | 196 |
| 23 | `counters`, `haste`, `layer-system`, `trample`, `until-end-of-turn-effects` | 27 | 176 | 16 | 212 |
| 24 | `ability-granting` | 3 | 179 | 7 | 219 |
| 25 | `static-anthems` | 3 | 182 | 5 | 224 |
| 26 | `as-enters-choices` | 2 | 184 | 2 | 226 |
| 27 | `flash-and-timing-permissions` | 2 | 186 | 2 | 228 |
| 28 | `put-onto-battlefield` | 3 | 189 | 3 | 231 |
| 29 | `lifelink`, `trigger-doubling` | 5 | 194 | 4 | 235 |
| 30 | `resolution-payments` | 3 | 197 | 2 | 237 |
| 31 | `reveal-from-library` | 3 | 200 | 2 | 239 |
| 32 | `triggered-mana-abilities` | 3 | 203 | 2 | 241 |
| 33 | `double-faced-cards`, `mana-cost-symbols` | 11 | 214 | 7 | 248 |
| 34 | `delayed-triggers`, `enter-attacking` | 7 | 221 | 4 | 252 |
| 35 | `command-zone-abilities` | 2 | 223 | 1 | 253 |
| 36 | `creature-sourced-damage` | 2 | 225 | 1 | 254 |
| 37 | `game-win-and-loss-effects` | 2 | 227 | 1 | 255 |
| 38 | `equipment`, `hexproof-and-ward` | 8 | 235 | 4 | 259 |
| 39 | `first-and-double-strike`, `planeswalkers` | 11 | 246 | 5 | 264 |
| 40 | `play-from-exile` | 5 | 251 | 2 | 266 |
| 41 | `menace`, `multiple-blockers` | 5 | 256 | 2 | 268 |
| 42 | `play-from-graveyard` | 5 | 261 | 2 | 270 |
| 43 | `bounce`, `commander-zone-replacement`, `replacement-pipeline` | 26 | 287 | 10 | 280 |
| 44 | `restrictions` | 3 | 290 | 2 | 282 |
| 45 | `protection` | 5 | 295 | 2 | 284 |
| 46 | `change-targets`, `copying` | 11 | 306 | 4 | 288 |
| 47 | `attack-requirements` | 3 | 309 | 1 | 289 |
| 48 | `emblems` | 3 | 312 | 1 | 290 |
| 49 | `monarch` | 3 | 315 | 1 | 291 |
| 50 | `flicker`, `sagas` | 8 | 323 | 2 | 293 |
| 51 | `control-change` | 5 | 328 | 1 | 294 |
| 52 | `extra-turns-and-phases` | 5 | 333 | 1 | 295 |
| 53 | `station`, `type-changing` | 6 | 339 | 1 | 296 |
| 54 | `color-changing`, `opening-hand-actions` | 5 | 344 | 1 | 297 |
| 55 | `life-change-locks`, `phasing` | 7 | 351 | 1 | 298 |
| 56 | `face-down-permanents` | 8 | 359 | 1 | 299 |
| 57 | `companion`, `format-boundary` | 13 | 372 | 1 | 300 |

Capabilities no staple needs, with their closure costs: `divided-effects` (2), `mana-replacement` (3), `split-and-adventure-cards` (5), `effect-handler-registry` (8).

What the order says:

- **Steps 1 to 4 cost 17 points and take coverage from 82 to 102.** They add:
  - the tutor that puts a card into hand;
  - nonland permanents that enter tapped;
  - life gain and loss;
  - the any-cause command-zone choice;
  - the target model;
  - "can't be countered".

  The command-zone choice is cheap at 2 points because it reuses the pending choice that lethal damage already queues.
- **Step 11 is the biggest single investment.** It costs 47 points and unlocks 29 staples at once. It adds:
  - the trigger system and its closed-event prerequisite;
  - the characteristic model;
  - object identity, which tokens and leaves-the-battlefield triggers need;
  - tokens and leaves-the-battlefield triggers themselves;
  - sacrifice-self mana costs.
- **Step 23 brings in the layer system**, together with counters, haste, trample, and until-end-of-turn effects. That is 27 points for 16 staples. Ability granting (step 24, 7 staples) and anthems (step 25, 5 staples) then follow cheaply.
- **The replacement pipeline comes late, at step 43.** Together with bounce and command-zone replacement it costs 26 points and unlocks 10 staples, Cyclonic Rift among them.
- **The tail is single cards.** Every step from 47 to 57 unlocks one staple, except step 50. The last step is the companion mechanic and its format boundary, for Jegantha.

## Coverage Curve And Sensitivity

Cumulative effort needed to cover at least the given number of staples (`curve` in `staple-coverage.json`):

| Staples | Unweighted | Rank-weighted | Frameworks doubled |
| --- | --- | --- | --- |
| 50 | 0 | 0 | 0 |
| 100 | 17 | 16 | 33 |
| 150 | 104 | 106 | 188 |
| 200 | 176 | 171 | 221 |
| 250 | 221 | 224 | 306 |
| 300 | 372 | 372 | 488 |

- **Rank-weighted.** Each staple's gain is 1 / log2(1 + its position within its group), so a top nonland or a top land counts most. Its first ten steps are `tutor-to-hand`, `cant-be-countered+commander-zone-choice-any-cause`, `life-gain-and-loss-effects+target-model`, `enters-tapped-permanents`, `library-placement+pending-decisions`, `graveyard-recursion`, `general-sweepers+modal-spells`, `mana-from-effects`, `alternative-and-additional-costs+cost-model+sacrifice-outlets`, `attack-taxes`. That is the unweighted opening, slightly reordered.
- **Frameworks doubled.** Every framework's effort is doubled. Its first ten steps are `tutor-to-hand`, `enters-tapped-permanents`, `life-gain-and-loss-effects`, `cant-be-countered+commander-zone-choice-any-cause`, `graveyard-recursion`, `general-sweepers+modal-spells+target-model`, `alternative-and-additional-costs+cost-model+sacrifice-outlets`, `attack-taxes`, `creature-sourced-damage`, `deathtouch`. The opening barely moves, but the middle of the curve gets steeper, because the trigger, layer, and replacement frameworks dominate it.

The order holds up where the roadmap needs it to: cheap mechanics and the target model first, then the trigger system, then layers, then replacement.

## Game Changer Staples

The 16 staples on the Commander Game Changer list. None is supported today. The last column is the unweighted step that unlocks each one.

| Card | Position | Supported | Unlocked at step |
| --- | --- | --- | --- |
| Rhystic Study | 30 | no | 19 |
| Cyclonic Rift | 40 | no | 43 |
| Demonic Tutor | 50 | no | 1 |
| Smothering Tithe | 56 | no | 19 |
| Fierce Guardianship | 58 | no | 6 |
| Jeska's Will | 86 | no | 40 |
| Vampiric Tutor | 90 | no | 9 |
| Teferi's Protection | 91 | no | 55 |
| Enlightened Tutor | 108 | no | 9 |
| Mystical Tutor | 126 | no | 9 |
| Worldly Tutor | 143 | no | 9 |
| Force of Will | 155 | no | 11 |
| Farewell | 162 | no | 5 |
| Crop Rotation | 190 | no | 6 |
| Gamble | 235 | no | 16 |
| Orcish Bowmasters | 256 | no | 27 |

Five of the tutors unlock at steps 1 and 9. Rhystic Study and Smothering Tithe wait for the unless-pays choice (step 19). Cyclonic Rift waits for the replacement pipeline (step 43), and Teferi's Protection for phasing and life locks (step 55).

## What A Non-Commander Format Would Need

The ranking is for Commander only, as the owner decided. Another format would need:

- **A format boundary.** The engine has none today (`cap.format-boundary`; see D1's "Format And Variant Modeling"). A second format needs it first: deck construction, starting life, player count, and a sideboard where the format has one.
- **Its own staple data.** Grimoire has none for any other format yet, and EDHREC covers Commander only, so a new format needs its own staple source and its own gate.
- **Few new capabilities.** Of the 96 absent capabilities, only three are specific to Commander: the any-cause command-zone choice, the command-zone replacement, and command-zone abilities. Companion is played in every constructed format, and every framework serves all formats.
- **A different order.** Constructed formats have more instants and more counter-play. That would likely move flash and timing permissions, alternative costs, and the trigger system earlier. This is an expectation, not a measurement.

## Change Log From The Draft Taxonomy

Draft D2 had 89 capabilities after lane R1. D1's "Taxonomy Changes From The Starting List" records the changes from 78 to 89. Mapping and lane R3 added 26 mechanics and reworded 4 draft entries: `ability-granting`, `copying`, `edicts`, `restrictions`. In those entries, `ability-granting` now covers grants on the object itself and on spells on the stack, for any duration, while end-of-turn changes to power, toughness, and keywords belong to `until-end-of-turn-effects`; `copying` covers copies of abilities on the stack; `edicts` covers a sacrifice the controller chooses; and `restrictions` covers landwalk. After lane R3's third round, the added `library-placement` was widened to include putting a card from a search back into the same library. The final D2 has 115 capabilities: 15 frameworks, 2 of them present, and 100 mechanics, 17 of them present. The absent effort totals 390 points, of which 372 are needed by some staple. The deck milestones (D10, `deck-milestones.md`) then added 10 capabilities that only precon cards need (9 mechanics and 1 framework, 28 points), and clarified that `split-and-adventure-cards` includes casting the adventurer later from exile. D2 now has 125 capabilities and 418 absent points. The staple ranking's steps did not change; `staple-coverage.json` was regenerated with the new D2 digest.

| Added capability | Effort | Prerequisites | Rules | Staples listing it |
| --- | --- | --- | --- | --- |
| `as-enters-choices` | 2 | none | 614.12, 614.1c | 2 |
| `attack-requirements` | 3 | none | 508.1d | 1 |
| `cant-be-countered` | 2 | none | 101.2 | 8 |
| `cast-during-resolution` | 5 | `alternative-and-additional-costs`, `object-identity`, `pending-decisions` | 601.2, 701.57, 702.85 | 8 |
| `change-targets` | 3 | `target-model` | 115.7 | 2 |
| `color-changing` | 2 | `layer-system` | 613.1e | 1 |
| `command-zone-abilities` | 2 | none | 113.6, 408 | 1 |
| `companion` | 5 | `format-boundary` | 702.139 | 1 |
| `computed-amounts` | 3 | none | 608.2h | 27 |
| `creature-sourced-damage` | 2 | none | 120, 701.14 | 1 |
| `emblems` | 3 | none | 114 | 1 |
| `enter-attacking` | 2 | none | 508.4 | 2 |
| `enters-tapped-permanents` | 1 | none | 614.1d | 1 |
| `face-down-permanents` | 8 | `layer-system` | 701.40, 708 | 1 |
| `game-win-and-loss-effects` | 2 | none | 104.2b, 104.3e | 1 |
| `library-placement` | 3 | `pending-decisions` | 401.4 | 7 |
| `life-change-locks` | 2 | `layer-system` | 119.7, 119.8 | 1 |
| `opening-hand-actions` | 3 | `pending-decisions` | 103.6 | 1 |
| `play-from-graveyard` | 5 | `object-identity` | 702.34 | 2 |
| `player-group-scopes` | 1 | none | 101.4, 102.3 | 12 |
| `put-onto-battlefield` | 3 | `pending-decisions` | 110.2a | 8 |
| `resolution-payments` | 3 | `pending-decisions` | 119.4, 608.2d | 3 |
| `reveal-from-library` | 3 | none | 701.20 | 4 |
| `station` | 3 | `cost-model`, `counters`, `type-changing` | 702.184, 722 | 1 |
| `tap-untap-effects` | 2 | none | 502.3, 701.26 | 7 |
| `trigger-doubling` | 3 | `trigger-system` | 603.2d | 4 |

Considered and not added:

- `target-filters`: new target kinds belong to `target-model`, which holds legality filters in one place.
- `general-entry-triggers`: entry triggers of other permanents belong to `trigger-system`.

## Mapping Judgment Calls

These calls apply to all 300 staples. The individual calls are in D5's notes.

- **Commander cards outside the battlefield and the stack.** A commander card exiled from a graveyard, discarded, milled, or put into a library from hand could also go to the command zone. That case is not mapped; the any-cause choice covers permanents and spells only.
- **Lethal damage and zero toughness.** These deaths already queue the present choice (`cap.commander-sba-zone-choice`), so damage-based sweepers do not list the any-cause choice.
- **Bounce and tuck.** A commander returned to hand or put into a library needs `cap.commander-zone-replacement` (rule 903.9b).
- **Fixed target kinds.** A destroy or exile that fits today's fixed kinds needs nothing new.
- **Conditions that compare a game-state value**, such as a threshold on total toughness, count as part of the card's own trigger or static check, not `computed-amounts`. This is a known gap in D2.
- **Fixed life loss for the controller.** The engine already has this, so it needs nothing new.
- **Poison.** Etali's back face needs a poison-loss check that no capability owns. D5 notes the gap; it is not mapped.
