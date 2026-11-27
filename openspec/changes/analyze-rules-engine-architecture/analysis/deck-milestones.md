# Deck-Playability Milestones

TL;DR: four Commander precons, picked by how often their commanders are played, make up one playtest table. None is close to playable today: each has 7 to 17 supported cards, and each needs 240 to 284 points of capability work plus 70 to 80 cards authored. Following the staple ranking (D7), the first deck becomes playable only after every staple's capabilities exist, at 390 points. Building deck-first instead makes Breed Lethality (Atraxa) playable at 240 points. At that point 189 staples are unlocked, against 259 under the staple order at the same cost. All four decks are playable at 346 points deck-first, against 405 in the staple order. D8 presents both orders, and the owner picks one at task 8.4.

## Sources And Terms

Every read and download on 2026-11-27 (UTC):

| Time | What | Result |
| --- | --- | --- |
| About 18:05 | Wizards' General Terms, `https://company.wizards.com/en/legal/terms` | Section 2.2(i) bars agents, robots, and scripts. The agent stopped before reading any decklist and asked the owner |
| About 18:10 | Archidekt terms, `https://archidekt.com/terms`, after its home page and a missing page at `/precons` | Bars automated requests; its precon lists are community copies |
| 18:10 to 18:24 | `mtg.wtf` deck pages `c17/draconic-domination`, `fic/scions-spellcraft-final-fantasy-xiv`, `c17/vampiric-bloodlust`, `c16/breed-lethality`, read once each with page-text extraction | A deviation: these were read before the owner confirmed the site. Their transcription is kept ignored and serves only as a cross-check |
| About 18:28 | Moxfield terms, `https://moxfield.com/help/terms` (effective 2026-07-09) | Section 4c bars both automated access and copying by hand |
| 18:31:47 to 18:31:56 | MTGJSON `DeckList.json` and the four deck files from `https://mtgjson.com/api/v5/`, version `5.3.0+20261127` | Downloaded with the owner's approval into the ignored `.tmp/analysis/mtgjson/`. Digests are in `inputs.json` |
| About 18:45 | MTGJSON license, `https://mtgjson.com/license/` | MIT license, copyright Zach Halpern |

Exact times for the reads marked "about" were not captured. The order is exact.

**Credit.** Deck contents come from MTGJSON (`https://mtgjson.com`), under the MIT license. The four MTGJSON lists match the `mtg.wtf` transcription (`.tmp/analysis/precon-sample.txt`, SHA-256 `13656b3b74c11f420ee05cb7a04cfbcac1083192102a6c29a3ff76ff2614cb63`) card for card.

**EDHREC data.** The pick walked the EDHREC sample's commander order (design Decision 5). This file names only the four picked commanders and gives no EDHREC positions or counts. No commander was skipped.

## Picks

Each commander's candidate product is its first non-reprint print in a commander-type set in the seed. In each case the MTGJSON deck file lists that commander in its `commander` field. For Final Fantasy Commander, the regular Scions & Spellcraft deck was taken; MTGJSON's index also lists a Collector's Edition of it, which was neither downloaded nor checked. Because only the four picked files were downloaded, review cannot confirm that no other deck in the same product also lists the commander.

| Deck ID | Deck | Product | Commander | Identity |
| --- | --- | --- | --- | --- |
| 1 | Scions & Spellcraft (FINAL FANTASY XIV) | Final Fantasy Commander | Y'shtola, Night's Blessed | WUB |
| 2 | Vampiric Bloodlust | Commander 2017 | Edgar Markov | WBR |
| 3 | Draconic Domination | Commander 2017 | The Ur-Dragon | WUBRG |
| 4 | Breed Lethality | Commander 2016 | Atraxa, Praetors' Voice | WUBG |

The walk order is checked by review. `deck-extract` re-checks each pick:
- 100 cards from `commander` plus `mainBoard`;
- a single commander;
- no banned card;
- distinct color identities.

It found no banned card and no unresolved card.

**Known gaps:**
- Ban checks use the seed's `legalities`, which stand in for the ingested banlist snapshot the playtester checks. The two can differ.
- The support extract counts a Commander-legal card missing from the report's unsupported list as supported. That holds because the report was built from the same pinned seed.
- Precons in sets of another `set_type`, such as `draft_innovation` or `masters`, are never candidates.

## Today

| Deck | Distinct cards | Supported | Capability-ready | Blocked | Cards to author | Absent capabilities | Points to playable |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 Scions & Spellcraft | 92 | 17 | 14 | 61 | 75 | 68 | 284 |
| 2 Vampiric Bloodlust | 88 | 11 | 10 | 67 | 77 | 67 | 276 |
| 3 Draconic Domination | 87 | 7 | 15 | 65 | 80 | 58 | 249 |
| 4 Breed Lethality | 83 | 13 | 11 | 59 | 70 | 53 | 240 |

"Cards to author" counts every unsupported card. Each still needs its own definition once its capabilities exist, which is the per-card authoring cost that design Decision 9's area 10 addresses. The four decks together hold 309 distinct cards. Of those, 27 are supported today, 33 are unsupported staples already in D5, and 249 are mapped here.

## Two Orders

**Staple order.** D7's 57 unweighted steps run first, then the capabilities only the decks need. Those follow the greedy procedure of design Decision 8, with gain counted as distinct deck cards unlocked:

| Step | Capability | Points | Cumulative |
| --- | --- | --- | --- |
| 58 | `player-auras` | 3 | 375 |
| 59 | `face-down-exile` | 2 | 377 |
| 60 | `mana-payment-substitutes` | 3 | 380 |
| 61 | `mana-spent-records` | 3 | 383 |
| 62 | `split-and-adventure-cards` | 5 | 388 |
| 63 | `mana-retention` | 2 | 390 |
| 64 | `remove-from-combat` | 2 | 392 |
| 65 | `regeneration` | 2 | 394 |
| 66 | `block-multiple-attackers` | 3 | 397 |
| 67 | `exile-until-source-leaves` | 3 | 400 |
| 68 | `text-changing` | 5 | 405 |

Decks complete at these steps: Draconic Domination at step 63 (390 points), Breed Lethality at 66 (397), Scions & Spellcraft at 67 (400), and Vampiric Bloodlust at 68 (405). Every deck needs capabilities that no staple needs, so no deck completes before all 300 staples.

**Deck-first order.** Complete the deck with the cheapest remaining closure next:

| Order | Deck | Points added | Cumulative points | Staples unlocked | Staple order at the same cost |
| --- | --- | --- | --- | --- | --- |
| 1 | Breed Lethality | 240 | 240 | 189 | 259 staples, no deck |
| 2 | Draconic Domination | 59 | 299 | 253 | 284 staples, no deck |
| 3 | Vampiric Bloodlust | 24 | 323 | 257 | 293 staples, no deck |
| 4 | Scions & Spellcraft | 23 | 346 | 269 | 297 staples, no deck |

**The trade.**
- Deck-first reaches a playable deck about 150 points sooner (240 against 390). It costs about 70 staples at that point (189 against 259).
- It reaches all four decks 59 points sooner (346 against 405), with 269 of 300 staples unlocked.
- The first deck is still far off either way. It needs most of the frameworks, including triggers, layers, and replacement, before anything else.
- Within either order, the 70 to 80 cards to author per deck are a second cost of the same size. Area 10 of D8 addresses it.

## Mapping

Four mappers took about 62 cards each under D5's rules (`staple-coverage.md`, "Method" and "Mapping Judgment Calls"). The orchestrator then reconciled their outputs. `deck-capability-map.json` holds the result in canonical form, with a note for every judgment call and no Oracle text. 25 of the 249 cards are capability-ready.

**Capabilities added to D2** (none changes an existing effort or prerequisite):

| Capability | Kind | Effort | Prerequisites | Why |
| --- | --- | --- | --- | --- |
| `remove-from-combat` | mechanic | 2 | none | Taking a creature out of combat; no entry owned it |
| `exile-until-source-leaves` | mechanic | 3 | `object-identity` | Exile that lasts while its source stays |
| `player-auras` | mechanic | 3 | none | Curses enchant players; two mappers proposed it independently |
| `text-changing` | mechanic | 5 | `layer-system` | Rewriting a word in another card's text |
| `mana-retention` | mechanic | 2 | none | Mana that doesn't empty between steps |
| `face-down-exile` | mechanic | 2 | `object-identity` | Hidden exiled cards linked to their source |
| `block-multiple-attackers` | mechanic | 3 | none | One blocker on several attackers |
| `mana-spent-records` | framework | 3 | none | Which mana paid for a spell, for converge and mana riders |
| `regeneration` | mechanic | 2 | `remove-from-combat`, `replacement-pipeline` | Regeneration shields |
| `mana-payment-substitutes` | mechanic | 3 | `cost-model` | Convoke and delve |

D2 now has 125 capabilities. The definition of `split-and-adventure-cards` now says it includes casting the adventurer later from exile, which rule 716 makes part of an adventurer card.

These D2 edits changed D2's digest. `rank` was rerun twice with identical output, and `staple-coverage.json` was regenerated. D7's steps in all three runs are unchanged; only the list of capabilities no staple needs grew.

**Reconciliation calls:**
- The adventure's later cast from exile belongs to `split-and-adventure-cards`, not `play-from-exile` (Murderous Rider, Hypnotic Sprite).
- Partner is not mapped for a card in the 99 (Reyhan, Ikra Shidiqi). Partner pairs and "Partner with" are deck-construction matters, not game rules.
- Delve and convoke both use `mana-payment-substitutes` (Treasure Cruise, Dig Through Time, Lethal Scheme).
- A replacement effect from one permanent that changes how others enter needs `replacement-pipeline` (Blind Obedience, Authority of the Consuls, Master Biomancer). A permanent entering with its own counters needs only `counters`.
- Rebound is mapped as `delayed-triggers` plus `cast-during-resolution` (Consuming Vapors, Transpose, Taigam).

**Splits left as mapped (best effort):**
- A color check is mapped as `target-model` alone for Snuff Out's target filter, but with `characteristic-model` for Malakir Bloodwitch's protection color and Crosis's chosen color of cards in hand, as D5 itself is split.
- Fell the Mighty's power comparison is treated as part of its scope check.
- Licia's count of life gained this turn sits with `life-gain-and-loss-effects`.

Future changes refine these as they implement the cards (design Decision 17).

## Reproducibility

`tools/staple-coverage.mjs deck-extract` writes `milestone-decks.json` and `deck-support.json` from the pinned seed, coverage report, and MTGJSON files. `deck` writes `deck-milestones.json` from committed files only. It checks:
- every digest against `inputs.json`;
- that D5 support status matches the extract for staples;
- that the deck map holds exactly the unsupported deck cards that are not staples, in canonical form.

Two runs of each mode gave byte-identical output. SHA-256 values: `deck-milestones.json` `ee5d567696895dae2b94357204a8b51165924c5a84a7fd5253c52c3065668234`, and the regenerated `staple-coverage.json` `fe3544ccd75cea4c4e879a5d160dfe43f88beb447b6670b7e95a5072a2736780`.

In `deck-milestones.json`, the deck-only steps reuse `rank`'s step fields. There, `gain`, `staplesUnlocked`, and `cumulativeStaples` count distinct deck cards, not staples.
