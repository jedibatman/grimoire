# Reviewed Samples

TL;DR: Tasks 4.7 and 5.7 drew the samples of design Decision 15 from the regenerated support manifest: slice B's 21 productions and two characteristic rules (`characteristic.land-type-mana`, and `characteristic.land-card`, which slice A added and slice B widened), then slice C's 16 spell productions and `characteristic.spell-card`. Independent review lanes, subagents that did not write the grammar, checked each card's tree, spans, round trip, and lowered records against its Oracle text. In slice B they found one misread, Murmuring Bosk losing its Forest mana; `characteristic.land-type-mana` was fixed, the samples were redrawn, and a rereview found the card's rows correct. Slice B's implementation review then found that the first draw had read milestone-deck cards from the deck capability map, which lists only some of them; the redraw added nine rows, and a lane reviewed them. Three lanes reviewed slice C's 200 rows and found no misread. Task 6.16 drew slice D's `characteristic.legendary-permanent`, the minimal legend rule's characteristic rule, and a lane reviewed its 155 rows with no misread. All 1,019 rows (761 distinct cards) are now correct. The owner signs these tables off at task 8.2.

## Description

- **Draw.** Every user of a template when there are at most 25; otherwise up to 25 Complete users and up to 10 other users ranked by `SeededRank.Compute(<template id>, oracle id)`; plus every user that is a D5 staple (`staple-capability-map.json`) or a card in one of the four milestone decks (`milestone-decks.json`, commanders included). A user is a card with a tree node from the production, or a card the characteristic rule applies to. The `Set` column says which: `all` when every user is drawn, `seeded` for the ranked draw, `staple/deck` for a staple or milestone-deck card added beyond it. Slice B's rows come from the manifest at `17a5aba5`, slice C's from the manifest slice C commits, and slice D's from the manifest slice D commits.
- **Tree and round trip.** `Tree Digest` is the first 16 hex digits of the first face's tree digest in the manifest the row was drawn from. `Round Trip` is `exact` when rendering the tree reproduces the normalized text, so the card has no `round_trip_mismatch` reason; all 1,019 rows are `exact`.
- **Verdicts.** `correct` means the tree, the spans, the rendered text, and any lowered records and characteristic-rule records agree with the card. A Partial or Failed card is correct when its unmapped spans and blockers are the right ones.
- **The misread and its fix.** Murmuring Bosk (Land — Forest) prints a pain-land mana line, and the first draft of `characteristic.land-type-mana` skipped any land with a mana line of its own, so the Forest type's green mana was dropped with no reason. The rule now applies to every nonbasic land with basic land types, beside any printed mana line; Bosk is the only catalog card this changes, and it stays Partial for its Treefolk reveal line. It was flagged under `activated.mana-self-damage` and `characteristic.land-card`, and it is now also drawn under `characteristic.land-type-mana`.
- **Notes the slice B lanes raised that are not misreads.** They are coverage gaps for later entries:
  - The record schema refuses a colored cycling cost (Secluded Steppe, Tranquil Thicket, Desert of the Indomitable) and a tap-only activated cost (Sigiled Starfish's scry), and a fetch for land types other than exactly Plains and Island; each is `lowering_rejected` with no detail.
  - Common land lines have no production: gain-land and bounce-land enter triggers, surveil, "one mana of any color", charge and storage counters, "Scry 2", typed landcycling (Basic landcycling, Halflingcycling), and enters-tapped conditions naming three or more of a type or a Mount or Vehicle.
  - Threshold is a catalog keyword the text reads as an ability word, so the Odyssey threshold lands show `keyword_facts_mismatch`; they stay Partial for their unmapped lines anyway.
  - The Snow supertype has no reason recorded, unlike Legendary; no sampled card's text reads Snow.
- **Notes the slice C lanes raised that are not misreads.**
  - The record schema accepts a target player's draw only with an X amount, so a fixed "Target player draws N cards" (Inspiration, Opportunity, Overflowing Insight) reads correctly but is `lowering_rejected` with no detail; Deep Analysis, Ancestral Vision, Comparative Analysis, and Path of the Enigma would meet the same limit once their other lines are read.
  - Unmake and Gut Shot compile Complete but are not Covered: the generated scenario cannot pay a hybrid or Phyrexian symbol (`scenario_cost_unpayable`), as with the 13 approved exceptions.
  - Riders stay unread rather than folded into a record: Infusion (Foolish Fate), Dash Hopes' self-counter trigger, Decode Transmissions' Void line, Remand's return-to-hand counter, and wither on Puncture Blast (`not_lowerable` with `keyword:wither`).
  - Common spell lines have no production: "This spell can't be countered.", cost reductions, alternative and additional costs, a bare "You gain N life.", "is colorless", flicker, Scry and Proliferate in spell text; Delve and Undaunted are recognized keywords that do not lower.

| Template | Users | Complete Users | Seeded Draw | Tracked Cards Added | Reviewed | Misreads Left |
| --- | --- | --- | --- | --- | --- | --- |
| `activated.mana` | 1,140 | 312 | 35 | 92 | 127 | 0 |
| `activated.mana-land-count` | 1 | 1 | 1 | 0 | 1 | 0 |
| `activated.mana-self-damage` | 33 | 26 | 32 | 0 | 32 | 0 |
| `activated.draw` | 150 | 73 | 35 | 3 | 38 | 0 |
| `activated.scry` | 18 | 10 | 18 | 0 | 18 | 0 |
| `activated.search-basic-land` | 20 | 17 | 20 | 0 | 20 | 0 |
| `activated.fetch` | 15 | 2 | 15 | 0 | 15 | 0 |
| `activated.untap-artifact` | 3 | 2 | 3 | 0 | 3 | 0 |
| `keyword.cycling` | 297 | 47 | 35 | 0 | 35 | 0 |
| `triggered.self-enters-scry` | 29 | 19 | 29 | 0 | 29 | 0 |
| `triggered.self-enters-exile-graveyard` | 4 | 2 | 4 | 0 | 4 | 0 |
| `static.enters-tapped` | 514 | 168 | 35 | 30 | 65 | 0 |
| `static.enters-tapped-unless-control-subtype` | 25 | 10 | 25 | 0 | 25 | 0 |
| `static.enters-tapped-unless-basic-lands` | 10 | 10 | 10 | 0 | 10 | 0 |
| `static.enters-tapped-unless-other-lands` | 15 | 10 | 15 | 0 | 15 | 0 |
| `static.enters-tapped-unless-opponents-lands` | 8 | 8 | 8 | 0 | 8 | 0 |
| `static.enters-pay-life-or-tapped` | 11 | 10 | 11 | 0 | 11 | 0 |
| `static.enters-reveal-or-tapped` | 10 | 10 | 10 | 0 | 10 | 0 |
| `static.no-maximum-hand-size` | 21 | 4 | 21 | 0 | 21 | 0 |
| `static.cost-reduction` | 8 | 5 | 8 | 0 | 8 | 0 |
| `static.untap-artifacts-each-untap` | 1 | 1 | 1 | 0 | 1 | 0 |
| `characteristic.land-type-mana` | 102 | 78 | 35 | 14 | 49 | 0 |
| `characteristic.land-card` | 1,117 | 283 | 35 | 84 | 119 | 0 |
| `spell.destroy-target` | 28 | 6 | 16 | 0 | 16 | 0 |
| `spell.destroy-target-lose-life` | 1 | 1 | 1 | 0 | 1 | 0 |
| `spell.exile-target` | 16 | 5 | 16 | 0 | 16 | 0 |
| `spell.exile-target-lose-life` | 1 | 1 | 1 | 0 | 1 | 0 |
| `spell.exile-creature-controller-gains-life` | 1 | 1 | 1 | 0 | 1 | 0 |
| `spell.counter-target-spell` | 41 | 5 | 15 | 1 | 16 | 0 |
| `spell.damage-any-target` | 103 | 26 | 35 | 0 | 35 | 0 |
| `spell.draw` | 319 | 17 | 27 | 7 | 34 | 0 |
| `spell.draw-lose-life` | 6 | 2 | 6 | 0 | 6 | 0 |
| `spell.you-and-target-opponent-draw` | 1 | 1 | 1 | 0 | 1 | 0 |
| `spell.target-player-draws-x` | 9 | 2 | 9 | 0 | 9 | 0 |
| `spell.destroy-all-creatures` | 8 | 1 | 8 | 0 | 8 | 0 |
| `spell.destroy-all-creatures-gain-life` | 2 | 1 | 2 | 0 | 2 | 0 |
| `spell.destroy-unenchanted-creatures` | 1 | 1 | 1 | 0 | 1 | 0 |
| `spell.damage-each-creature-by-count` | 1 | 1 | 1 | 0 | 1 | 0 |
| `spell.search-land-subtype` | 2 | 2 | 2 | 0 | 2 | 0 |
| `characteristic.spell-card` | 533 | 68 | 35 | 15 | 50 | 0 |
| `characteristic.legendary-permanent` | 4,175 | 31 | 35 | 100 | 155 | 0 |

## `activated.mana`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Savai Crystal | complete | seeded | `a5bff50ebcdfe0ea` | exact | correct |  |
| Seashell Cameo | complete | seeded | `ccd26d5b80d036bb` | exact | correct |  |
| New Benalia | complete | seeded | `43b89fa9e90b7623` | exact | correct |  |
| Manakin | complete | seeded | `263752d8f95fd06e` | exact | correct |  |
| Waterfront District | complete | seeded | `8168af34eb5aa32a` | exact | correct |  |
| Treno, Dark City | complete | seeded | `4d381ac86cd2be7f` | exact | correct |  |
| Blighted Cataract | complete | seeded | `eecd360182aacced` | exact | correct |  |
| Temple of Epiphany | complete | seeded | `946c9c1a3aab6aaa` | exact | correct |  |
| Azorius Signet | complete | seeded | `e6cda9e94fa95670` | exact | correct |  |
| Urborg Elf | complete | seeded | `64a3f2506a0ce8fd` | exact | correct |  |
| Rakdos Guildgate | complete | seeded | `7fb5bfa6cc6f8965` | exact | correct |  |
| Sandsteppe Citadel | complete | seeded | `af558635563e6b85` | exact | correct |  |
| Llanowar Wastes | complete | seeded | `2f9b49fa2d809d7a` | exact | correct |  |
| Tranquil Expanse | complete | seeded | `990fec19e3725857` | exact | correct |  |
| Horizon Canopy | complete | seeded | `b0bfaa7fafde4128` | exact | correct | life:1 cost lowered correctly; tier=not_supported despite complete outcome is engine-side |
| Sungrass Prairie | complete | seeded | `0de907bf724e5890` | exact | correct |  |
| Silent Clearing | complete | seeded | `585699747c6b19f7` | exact | correct | life:1 cost lowered correctly; tier=not_supported despite complete outcome is engine-side |
| Druid of the Anima | complete | seeded | `d138cd7414c6a022` | exact | correct |  |
| Tigereye Cameo | complete | seeded | `9e11ee8e397aa466` | exact | correct |  |
| Witherbloom Campus | complete | seeded | `55d2b86088dc9b91` | exact | correct |  |
| Vine Trellis | complete | seeded | `f936a7dd654ce3cb` | exact | correct |  |
| Omashu City | complete | seeded | `5397f966f7660135` | exact | correct |  |
| Thought Vessel | complete | seeded | `cefcacf8345cb8cd` | exact | correct |  |
| Frontier Bivouac | complete | seeded | `622c6e388f318207` | exact | correct |  |
| Shivan Reef | complete | seeded | `010abee29a12f422` | exact | correct |  |
| Oakhollow Village | partial | seeded | `029951e2715db585` | exact | correct | restricted {G} line left unmapped rather than dropping the spend restriction; right |
| Iron Hills | partial | seeded | `91517214bb7e43d3` | exact | correct |  |
| Vault of Champions | partial | seeded | `87159668a255c1c5` | exact | correct | conditional enters-tapped (opponent count) left unmapped; right |
| Roiling Canopy | partial | seeded | `73af1c7e3967d2fd` | exact | correct |  |
| Soaring Seacliff | partial | seeded | `a87a67a36ceac13e` | exact | correct |  |
| Haven of the Spirit Dragon | partial | seeded | `574caa61af82d6fb` | exact | correct | restricted any-color line left unmapped; right |
| Secluded Steppe | partial | seeded | `a291a62feecca5aa` | exact | correct | lowering_rejected is the schema (hand-zone cost must be generic-only) refusing Cycling {W}; the lowered cycling record itself is right |
| Eclipsed Realms | partial | seeded | `9cbc939bde9e7ce1` | exact | correct |  |
| Intrepid Stablemaster | partial | seeded | `81a364674c80103a` | exact | correct |  |
| The Grey Havens | partial | seeded | `07f1174173ba0cef` | exact | correct | legend-rule blocker expected |
| Boros Garrison | partial | staple/deck | `cd0e076557a3fc9c` | exact | correct |  |
| Demolition Field | partial | staple/deck | `120613ec8229cb0e` | exact | correct |  |
| Llanowar Elves | complete | staple/deck | `6a80125ea5c441b3` | exact | correct |  |
| Dimir Signet | complete | staple/deck | `5bca19a43240dfbb` | exact | correct |  |
| Mind Stone | complete | staple/deck | `ac7cc5bf79f139ae` | exact | correct |  |
| Clifftop Retreat | complete | staple/deck | `ed87493e5efdbfbe` | exact | correct |  |
| Vivid Meadow | partial | staple/deck | `687b89d0998a5aec` | exact | correct | enters-tapped-with-counters not matched as plain enters-tapped; right |
| Reliquary Tower | complete | staple/deck | `cefcacf8345cb8cd` | exact | correct |  |
| Seaside Citadel | complete | staple/deck | `c577583ef33c7d90` | exact | correct |  |
| Timeless Lotus | partial | staple/deck | `879f126d0351b77e` | exact | correct | legend-rule blocker expected |
| Talisman of Dominance | complete | staple/deck | `1298a98d5d9e766e` | exact | correct |  |
| Choked Estuary | complete | staple/deck | `1d75744dffe2fdef` | exact | correct |  |
| Drowned Catacomb | complete | staple/deck | `bd17ee246a177244` | exact | correct |  |
| Exotic Orchard | complete | staple/deck | `ac6b788fd70b796a` | exact | correct | opponent_land_choice output |
| Delighted Halfling | partial | staple/deck | `11050f105a0d878f` | exact | correct |  |
| Gruul Signet | complete | staple/deck | `4c54ac8be79f6813` | exact | correct |  |
| Rootbound Crag | complete | staple/deck | `908411ddeaf715c4` | exact | correct |  |
| Battlefield Forge | complete | staple/deck | `cb3d0c6cbdd5ef1a` | exact | correct |  |
| Vivid Crag | partial | staple/deck | `50e51b4ea5b5b446` | exact | correct |  |
| Stone Quarry | complete | staple/deck | `74f851fddb3fbff7` | exact | correct |  |
| Elvish Mystic | complete | staple/deck | `6a80125ea5c441b3` | exact | correct |  |
| Hinterland Harbor | complete | staple/deck | `876735449d69c212` | exact | correct |  |
| Noble Hierarch | partial | staple/deck | `5b361e9da93aa500` | exact | correct | exalted not_lowerable expected |
| Skycloud Expanse | complete | staple/deck | `e6cda9e94fa95670` | exact | correct |  |
| Sol Ring | complete | staple/deck | `90c10c7e3c4a0cea` | exact | correct |  |
| Arcane Signet | complete | staple/deck | `8d0da84c208d94eb` | exact | correct |  |
| Simic Signet | complete | staple/deck | `6a270566d6bdb256` | exact | correct |  |
| Talisman of Hierarchy | complete | staple/deck | `3d5467a381cbf093` | exact | correct |  |
| Caves of Koilos | complete | staple/deck | `bcb735eaab9b1ea7` | exact | correct |  |
| Darkwater Catacombs | complete | staple/deck | `5bca19a43240dfbb` | exact | correct |  |
| Talisman of Creativity | complete | staple/deck | `d176f2c390ac8eb7` | exact | correct |  |
| Wind-Scarred Crag | partial | staple/deck | `a5690d8e090ff4e8` | exact | correct |  |
| Glacial Fortress | complete | staple/deck | `0ffbba5bd34aa530` | exact | correct |  |
| Command Tower | complete | staple/deck | `8d0da84c208d94eb` | exact | correct |  |
| Boros Signet | complete | staple/deck | `08a86aec11abcb3e` | exact | correct |  |
| White Auracite | partial | staple/deck | `1194e56e88905078` | exact | correct |  |
| Ash Barrens | partial | staple/deck | `3b3857de9a47ce8f` | exact | correct | Basic landcycling unmapped, keyword_facts_mismatch follows; right reasons |
| Worn Powerstone | complete | staple/deck | `911f0b24200f5fb0` | exact | correct |  |
| Golgari Rot Farm | partial | staple/deck | `eeb075cb5d55d7ed` | exact | correct |  |
| Izzet Signet | complete | staple/deck | `18d6dfdf28a56fe3` | exact | correct |  |
| Arcane Sanctum | complete | staple/deck | `bcf5fc77c5bd7383` | exact | correct |  |
| Urborg Volcano | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Golgari Signet | complete | staple/deck | `283de3e8c51587a6` | exact | correct |  |
| Orzhov Basilica | partial | staple/deck | `c206836c3664d1a2` | exact | correct |  |
| Bojuka Bog | complete | staple/deck | `1b23284a1906e107` | exact | correct |  |
| Orzhov Signet | complete | staple/deck | `10e6055470421ace` | exact | correct |  |
| Talisman of Progress | complete | staple/deck | `e7d7960865c74ab3` | exact | correct |  |
| Talisman of Conviction | complete | staple/deck | `6fa39031a01e5793` | exact | correct |  |
| Talisman of Impulse | complete | staple/deck | `4a521bfeb0a4d7c0` | exact | correct |  |
| Vivid Marsh | partial | staple/deck | `2d0e7a4229943652` | exact | correct |  |
| Forsaken Sanctuary | complete | staple/deck | `6ea6de02f313fc0e` | exact | correct |  |
| Underground River | complete | staple/deck | `0e4fb3283fa2ef5d` | exact | correct |  |
| Shineshadow Snarl | complete | staple/deck | `0851f2e39fe3d335` | exact | correct | reveal Plains or Swamp, else enters tapped; tap for W or B |
| Sulfur Falls | complete | staple/deck | `11c3a7e1f10a66b7` | exact | correct |  |
| Talisman of Indulgence | complete | staple/deck | `85adf3101dcd0aea` | exact | correct |  |
| Opal Palace | partial | staple/deck | `5260cb1c24e9ff33` | exact | correct | commander-identity line with rider left unmapped rather than matched on prefix; right |
| Sunken Ruins | complete | staple/deck | `1343af19afaeafe6` | exact | correct | hybrid {U/B} cost expands to 6 mana abilities (2 cost colors x 3 output groups); accepted behaviour |
| Boros Guildgate | complete | staple/deck | `74f851fddb3fbff7` | exact | correct |  |
| Kabira Crossroads | partial | staple/deck | `3250a02afda3621f` | exact | correct |  |
| Fetid Heath | complete | staple/deck | `18b12c7c5713c664` | exact | correct | hybrid {W/B} cost expands to six mana abilities, one per cost color and output group (accepted behaviour) |
| Woodland Cemetery | complete | staple/deck | `d59997166f528600` | exact | correct |  |
| Mystic Monastery | complete | staple/deck | `18ca87c29151d89d` | exact | correct |  |
| Crumbling Necropolis | complete | staple/deck | `1880ede52f900c13` | exact | correct |  |
| Crucible of the Spirit Dragon | partial | staple/deck | `dbfb7ede4d34cb81` | exact | correct |  |
| Rakdos Signet | complete | staple/deck | `959111459c74f241` | exact | correct |  |
| Vivid Creek | partial | staple/deck | `c35eb625f4ca9eb8` | exact | correct |  |
| Commander's Sphere | complete | staple/deck | `824ee272051be01c` | exact | correct | sacrifice-only cost (no tap) lowered correctly |
| Dreadship Reef | partial | staple/deck | `387671d89da96e40` | exact | correct |  |
| Dreamstone Hedron | complete | staple/deck | `89d5d5bbdfbb2d89` | exact | correct |  |
| Isolated Chapel | complete | staple/deck | `dcfcdef32c1cd0f1` | exact | correct |  |
| Ignoble Hierarch | partial | staple/deck | `60bb59ef487ac34d` | exact | correct | exalted not_lowerable expected |
| Cinder Barrens | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Talisman of Resilience | complete | staple/deck | `64b45df74c2bb649` | exact | correct |  |
| Port Town | complete | staple/deck | `e225230f997c7c15` | exact | correct |  |
| Opulent Palace | complete | staple/deck | `099853e29099e0b5` | exact | correct |  |
| Rakdos Carnarium | partial | staple/deck | `b02ca7a7db594b16` | exact | correct |  |
| Talisman of Curiosity | complete | staple/deck | `cfc270fa9b96443c` | exact | correct |  |
| Fellwar Stone | complete | staple/deck | `ac6b788fd70b796a` | exact | correct | opponent_land_choice output |
| Jungle Shrine | complete | staple/deck | `46dd649816a2e630` | exact | correct |  |
| Avacyn's Pilgrim | complete | staple/deck | `299abd798a3fabff` | exact | correct |  |
| Azorius Chancery | partial | staple/deck | `bf85d30b5dabaca6` | exact | correct |  |
| Scavenger Grounds | partial | staple/deck | `b7ed9fc6d7c99fc4` | exact | correct |  |
| Vivid Grove | partial | staple/deck | `a4b8e20216fd56b7` | exact | correct |  |
| Fyndhorn Elves | complete | staple/deck | `6a80125ea5c441b3` | exact | correct |  |
| Savage Lands | complete | staple/deck | `7310487e81880c96` | exact | correct |  |
| Desolate Mire | complete | staple/deck | `10e6055470421ace` | exact | correct | {1},{T} adds W and B together |
| Orzhov Guildgate | complete | staple/deck | `6ea6de02f313fc0e` | exact | correct |  |
| Dragonskull Summit | complete | staple/deck | `bbd5d7476a12c7de` | exact | correct |  |
| Bloodfell Caves | partial | staple/deck | `88a6201d309eed91` | exact | correct |  |
| Akoum Refuge | partial | staple/deck | `88a6201d309eed91` | exact | correct |  |
| Scoured Barrens | partial | staple/deck | `344c4366e2744c96` | exact | correct |  |
| Nomad Outpost | complete | staple/deck | `4968e800988647f9` | exact | correct |  |

## `activated.mana-land-count`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Temple of the False God | complete | all | `f8ed7e202ab06cc5` | exact | correct |  |

## `activated.mana-self-damage`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Llanowar Wastes | complete | seeded | `2f9b49fa2d809d7a` | exact | correct |  |
| Battlefield Forge | complete | seeded | `cb3d0c6cbdd5ef1a` | exact | correct |  |
| Yavimaya Coast | complete | seeded | `dbf2fca0dc43a745` | exact | correct |  |
| Caves of Koilos | complete | seeded | `bcb735eaab9b1ea7` | exact | correct |  |
| Scabland | complete | seeded | `9f2895af9b66c73a` | exact | correct |  |
| Salt Flats | complete | seeded | `6ea1c7dd86bd833d` | exact | correct |  |
| Underground River | complete | seeded | `0e4fb3283fa2ef5d` | exact | correct |  |
| Talisman of Resilience | complete | seeded | `64b45df74c2bb649` | exact | correct |  |
| Talisman of Creativity | complete | seeded | `d176f2c390ac8eb7` | exact | correct |  |
| Skyshroud Forest | complete | seeded | `0c3d64b752a012fb` | exact | correct |  |
| Talisman of Hierarchy | complete | seeded | `3d5467a381cbf093` | exact | correct |  |
| Karplusan Forest | complete | seeded | `a9208d77d3bbf1fd` | exact | correct |  |
| Talisman of Dominance | complete | seeded | `1298a98d5d9e766e` | exact | correct |  |
| Talisman of Curiosity | complete | seeded | `cfc270fa9b96443c` | exact | correct |  |
| Talisman of Progress | complete | seeded | `e7d7960865c74ab3` | exact | correct |  |
| Caldera Lake | complete | seeded | `08fb2b76046a0660` | exact | correct |  |
| Elves of Deep Shadow | complete | seeded | `7da6efe3f54b3ef9` | exact | correct |  |
| Talisman of Conviction | complete | seeded | `6fa39031a01e5793` | exact | correct |  |
| Adarkar Wastes | complete | seeded | `9c35fef4e4f91e67` | exact | correct |  |
| Talisman of Indulgence | complete | seeded | `85adf3101dcd0aea` | exact | correct |  |
| Talisman of Unity | complete | seeded | `d62343ff0a91dacd` | exact | correct |  |
| Pine Barrens | complete | seeded | `10fec05340b4b8f0` | exact | correct |  |
| Shivan Reef | complete | seeded | `010abee29a12f422` | exact | correct |  |
| Brushland | complete | seeded | `f38b817955beab81` | exact | correct |  |
| Talisman of Impulse | complete | seeded | `4a521bfeb0a4d7c0` | exact | correct |  |
| Nomad Stadium | partial | seeded | `b43846595e03e6d7` | exact | correct | Threshold ability word gives keyword_facts_mismatch; second line correctly unmapped |
| Murmuring Bosk | partial | seeded | `4355fea0819e0a74` | exact | correct | Forest type gives {T}: Add {G} beside the printed {T}: Add {W} or {B} with 1 damage to you; land-card shape right; only reason is the unmapped Treefolk reveal line |
| Fogwell's Gym | partial | seeded | `cfe765fa06a5a0c7` | exact | correct | discard-a-card cost line correctly unmapped |
| Barbarian Ring | partial | seeded | `f2dbcf2c29fbd827` | exact | correct | Threshold ability word gives keyword_facts_mismatch; second line correctly unmapped |
| Cephalid Coliseum | partial | seeded | `c360335630871349` | exact | correct | Threshold ability word gives keyword_facts_mismatch; second line correctly unmapped |
| Cabal Pit | partial | seeded | `281aaaef837dc327` | exact | correct | Threshold ability word gives keyword_facts_mismatch; second line correctly unmapped |
| Centaur Garden | partial | seeded | `cebb747084551c76` | exact | correct | Threshold ability word gives keyword_facts_mismatch; second line correctly unmapped |

## `activated.draw`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Tower of Fortunes | complete | seeded | `886950c3f1a922f7` | exact | correct |  |
| Jayemdae Tome | complete | seeded | `8a4c28f31d9a916c` | exact | correct |  |
| Azorius Cluestone | complete | seeded | `9961febdb7d51d34` | exact | correct |  |
| Sultai Banner | complete | seeded | `a38bce3368dde286` | exact | correct |  |
| Rakdos Cluestone | complete | seeded | `82a64b13189a4d6c` | exact | correct |  |
| Sunbaked Canyon | complete | seeded | `200ac2e06c3c941f` | exact | correct |  |
| Parcel Myr | complete | seeded | `a1d7f0ace5d759e5` | exact | correct |  |
| The Surgical Bay | complete | seeded | `0a055671f4fb6cf8` | exact | correct |  |
| Slinking Skirge | complete | seeded | `5cd751fcf644e301` | exact | correct |  |
| Font of Fortunes | complete | seeded | `6f0b9ed579fe7e62` | exact | correct |  |
| Capashen Standard | complete | seeded | `549bb3e9db03999b` | exact | correct |  |
| Benalish Heralds | complete | seeded | `5a3c533ecd688002` | exact | correct |  |
| Sun-Blessed Peak | complete | seeded | `16f316a0802df9fb` | exact | correct |  |
| Abzan Banner | complete | seeded | `35e6d799b5db7f3d` | exact | correct |  |
| Mystic Archaeologist | complete | seeded | `45df83dc1376b63d` | exact | correct |  |
| The Autonomous Furnace | complete | seeded | `62b96d0e60387519` | exact | correct |  |
| War Room | complete | seeded | `446d00375826d58b` | exact | correct | life cost from commander color identity lowered via lifeFromCommanderColorIdentity |
| Airship Engine Room | complete | seeded | `e349310395c4bcf8` | exact | correct |  |
| Third Path Savant | complete | seeded | `05b452ce448c7466` | exact | correct |  |
| Greed | complete | seeded | `0cbb698722ceeada` | exact | correct |  |
| Omashu City | complete | seeded | `5397f966f7660135` | exact | correct |  |
| Alchemist's Apprentice | complete | seeded | `d18d451d66574cb6` | exact | correct |  |
| Orzhov Cluestone | complete | seeded | `a2b695ee4eb74d0d` | exact | correct |  |
| Azure Mage | complete | seeded | `0127894678e66164` | exact | correct |  |
| Courier's Capsule | complete | seeded | `aa3e075fbf1b8d7f` | exact | correct |  |
| Combat Courier | partial | seeded | `f402f3a0fe849de9` | exact | correct | Unearth unmapped; keyword mismatch expected |
| Spectral Sailor | partial | seeded | `573180e835daeb91` | exact | correct |  |
| Oath of Lim-Dûl | partial | seeded | `a71d690add894f5b` | exact | correct |  |
| Knife | partial | seeded | `f3a6cbf7df5e1536` | exact | correct | Equipment blocker, static and Equip correctly unmapped |
| Marker Beetles | partial | seeded | `21c8f1e324a8e744` | exact | correct |  |
| Niv-Mizzet, the Firemind | partial | seeded | `fc0ed155f1314ad5` | exact | correct |  |
| Basilica Skullbomb | partial | seeded | `476b1c4ea3928c11` | exact | correct |  |
| Maze Skullbomb | partial | seeded | `d634c84ab53c6be9` | exact | correct |  |
| Illvoi Galeblade | partial | seeded | `2e14d5ae93a173d9` | exact | correct |  |
| Agent's Toolkit | partial | seeded | `dbb3d3e4f2aeec2e` | exact | correct |  |
| Mind Stone | complete | staple/deck | `ac7cc5bf79f139ae` | exact | correct |  |
| Dreamstone Hedron | complete | staple/deck | `89d5d5bbdfbb2d89` | exact | correct |  |
| Commander's Sphere | complete | staple/deck | `824ee272051be01c` | exact | correct | commander_identity_choice output correct |

## `activated.scry`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Darksteel Pendant | complete | all | `e5f62b66a23c021a` | exact | correct |  |
| Witness of Tomorrows | complete | all | `7101b18b8b0eec84` | exact | correct |  |
| Stormcaller of Keranos | partial | all | `0651579bdf9b872d` | exact | correct |  |
| Seer's Lantern | complete | all | `d58acecf85fb1c91` | exact | correct |  |
| Soldevi Excavations | partial | all | `49a35d68623b7220` | exact | correct | {C}{U} lowers to two produces entries (both added); replacement clause correctly unmapped |
| Sonic Screwdriver | partial | all | `2b328ef524f47952` | exact | correct | 'one mana of any color' line unmapped (known) |
| Sunset Pyramid | partial | all | `11a425eb19a27045` | exact | correct |  |
| Oggyar Battle-Seer | partial | all | `321f01e8ddbfb8fc` | exact | correct |  |
| Prismari Campus | complete | all | `c2ea3e889c529eb2` | exact | correct |  |
| Silverquill Campus | complete | all | `e8a061eacfdf857a` | exact | correct |  |
| Watchful Automaton | complete | all | `8a8501521ade8f82` | exact | correct |  |
| Tidepool Turtle | complete | all | `8a8501521ade8f82` | exact | correct |  |
| Riddleform | partial | all | `a30edb9c847eb646` | exact | correct |  |
| Witherbloom Campus | complete | all | `55d2b86088dc9b91` | exact | correct |  |
| Lorehold Campus | complete | all | `cc3cbba91a9de458` | exact | correct |  |
| Quandrix Campus | complete | all | `e43ad0eb45c7d6f2` | exact | correct |  |
| Hedron Alignment | partial | all | `812a339185f642c0` | exact | correct |  |
| Sigiled Starfish | partial | all | `79b7d638e0805883` | exact | correct | tree correct; lowering_rejected because the schema's ValidActivationCost needs sacrifice, discard or mana, so a tap-only cost is refused |

## `activated.search-basic-land`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Frontier Guide | complete | all | `aefa2dd1d59a3066` | exact | correct |  |
| Diligent Farmhand | partial | all | `70f10b6865fe4edb` | exact | correct |  |
| Sakura-Tribe Elder | complete | all | `1ce7944562f22048` | exact | correct |  |
| Embodiment of Spring | complete | all | `8fd361a501f7205e` | exact | correct |  |
| Fabled Passage | complete | all | `780aa2655f346ca8` | exact | correct | untapIf minLands 4 correct |
| Unexplored Territory | complete | all | `2125b262af016f97` | exact | correct |  |
| Silkwing Scout | complete | all | `a4eda3ed3bc95ceb` | exact | correct |  |
| Escape Tunnel | partial | all | `4c9a1646c39d7139` | exact | correct |  |
| Warped Landscape | complete | all | `49ddac2ca67d39b0` | exact | correct |  |
| Promising Vein | complete | all | `2125b262af016f97` | exact | correct |  |
| Evolving Wilds | complete | all | `5941e9d9a3fb441d` | exact | correct |  |
| Hobbit Hole | partial | all | `f86562097f834d6c` | exact | correct | Halflingcycling unmapped; keyword mismatch expected |
| Terminal Moraine | complete | all | `a452c13b3db6b998` | exact | correct |  |
| Font of Fertility | complete | all | `3ade7ccbb4602c24` | exact | correct |  |
| Shire Terrace | complete | all | `2125b262af016f97` | exact | correct |  |
| Vibrant Cityscape | complete | all | `5941e9d9a3fb441d` | exact | correct |  |
| Wayfarer's Bauble | complete | all | `a46bb063180ee165` | exact | correct |  |
| Terramorphic Expanse | complete | all | `5941e9d9a3fb441d` | exact | correct |  |
| Dawntreader Elk | complete | all | `8b924269487d2905` | exact | correct |  |
| Oashra Cultivator | complete | all | `3b9d12bd013bdf13` | exact | correct |  |

## `activated.fetch`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Misty Rainforest | partial | all | `d32e88258b97bb21` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Grasslands | partial | all | `082155c5c27844f9` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Rocky Tar Pit | partial | all | `5f5fa3ce761c7154` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Polluted Delta | partial | all | `77d55e342b0fec2f` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Bloodstained Mire | partial | all | `f716c7eb0171ad9b` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Verdant Catacombs | partial | all | `198efbfa699431ff` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Arid Mesa | partial | all | `73c96c3180916ab1` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Flood Plain | complete | all | `3b6ec758dc2d48a9` | exact | correct | Plains/Island pair accepted by schema |
| Flooded Strand | complete | all | `6b5cd1f1231d8308` | exact | correct | Plains/Island pair accepted by schema |
| Bad River | partial | all | `333e2813735f24f2` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Wooded Foothills | partial | all | `2818660a902b1725` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Windswept Heath | partial | all | `79478cb13c4f89ab` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Mountain Valley | partial | all | `faa3298439b268e1` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Scalding Tarn | partial | all | `77ee19ef14e532be` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |
| Marsh Flats | partial | all | `fd57023f963af6f1` | exact | correct | lowering_rejected is the known non-Plains/Island subtype pair limit; tree correct |

## `activated.untap-artifact`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Filigree Sages | complete | all | `6cd900ce15c2f328` | exact | correct |  |
| Galvanic Key | partial | all | `3b13eb39a9da3879` | exact | correct |  |
| Voltaic Key | complete | all | `150780c550da16a8` | exact | correct |  |

## `keyword.cycling`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Raffine's Tower | complete | seeded | `77ccd465cb2c500c` | exact | correct |  |
| Jetmir's Garden | complete | seeded | `f01a6a9c83035540` | exact | correct |  |
| Pendrell Drake | complete | seeded | `1000bc956d50a91f` | exact | correct |  |
| Slippery Karst | complete | seeded | `3717c115eb36d871` | exact | correct |  |
| Savai Triome | complete | seeded | `2ce6fda04b5bcfbd` | exact | correct |  |
| Blasted Landscape | complete | seeded | `11778b2dee975872` | exact | correct |  |
| Primoc Escapee | complete | seeded | `1000bc956d50a91f` | exact | correct |  |
| Sandbar Merfolk | complete | seeded | `30feb540669b6b65` | exact | correct |  |
| Remote Isle | complete | seeded | `6b9db6826b16da23` | exact | correct |  |
| Zagoth Triome | complete | seeded | `481e402f87193feb` | exact | correct |  |
| Fetid Pools | complete | seeded | `dabbc32af37e47b0` | exact | correct |  |
| Raugrin Triome | complete | seeded | `35f94c9d6a1e0619` | exact | correct |  |
| Drifting Meadow | complete | seeded | `18d2fd64ff060f87` | exact | correct |  |
| Xander's Lounge | complete | seeded | `648638d5fd426e9d` | exact | correct |  |
| Ketria Crystal | complete | seeded | `4a79a86d36445fa7` | exact | correct |  |
| Shimmerscale Drake | complete | seeded | `1000bc956d50a91f` | exact | correct |  |
| Canyon Slough | complete | seeded | `ad7d0754d194a4bd` | exact | correct |  |
| Rain-Slicked Copse | complete | seeded | `f0d4c64bbd1d224a` | exact | correct |  |
| Hundroog | complete | seeded | `f3b810fd324463ec` | exact | correct |  |
| Spara's Headquarters | complete | seeded | `ca1e569502137c35` | exact | correct |  |
| Ridge Rannet | complete | seeded | `30feb540669b6b65` | exact | correct |  |
| Keeneye Aven | complete | seeded | `1000bc956d50a91f` | exact | correct |  |
| Moaning Wall | complete | seeded | `8699f30b1ef2f640` | exact | correct |  |
| Ketria Triome | complete | seeded | `30e7196b83af1aba` | exact | correct |  |
| Irrigated Farmland | complete | seeded | `c1a1788b31e32586` | exact | correct |  |
| Inferno Jet | partial | seeded | `4df30e747c375e7e` | exact | correct |  |
| Censor | partial | seeded | `fbaae8032736133a` | exact | correct | card_shape blocker for instant; colored cycling cost {U} would also be rejected by the hand-zone schema |
| Migration Path | partial | seeded | `e9a2ae56da67b71f` | exact | correct |  |
| Gallant Strike | partial | seeded | `0cae4591d33e103c` | exact | correct |  |
| Slipstream Eel | partial | seeded | `e927ae97723d0b4c` | exact | correct | colored cycling cost {1}{U} would also be rejected by the hand-zone schema |
| Rapid Decay | partial | seeded | `dee33ca6b6677435` | exact | correct |  |
| Desert of the Indomitable | partial | seeded | `b605c0ca129875b0` | exact | correct | tree correct; lowering_rejected because a hand-zone cost must be generic only and cycling {1}{G} has colored mana |
| Capital City | partial | seeded | `e4b155e82526ce0f` | exact | correct | 'one mana of any color' line unmapped (known) |
| Wasteland Scorpion | partial | seeded | `ddc02a122f0726e3` | exact | correct |  |
| Stall Out | partial | seeded | `9d81f65f8b6914f5` | exact | correct |  |

## `triggered.self-enters-scry`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Temple of Abandon | complete | seeded | `70c70c45eff86d24` | exact | correct |  |
| Temple of Triumph | complete | seeded | `44d1c7e3906033ec` | exact | correct |  |
| Temple of Plenty | complete | seeded | `c35cb27c5be18973` | exact | correct |  |
| Thaumaturge's Familiar | complete | seeded | `1b16b55279a2099b` | exact | correct |  |
| Temple of Silence | complete | seeded | `f0547e3fe22735a9` | exact | correct |  |
| Temple of Mystery | complete | seeded | `3ec6d095a66baf0d` | exact | correct |  |
| Silver Raven | complete | seeded | `d542385cb3e1073c` | exact | correct |  |
| New Benalia | complete | seeded | `43b89fa9e90b7623` | exact | correct |  |
| Senate Griffin | complete | seeded | `1b16b55279a2099b` | exact | correct | tree is right; tier not_supported is not from the tree (likely the hybrid mana cost) |
| Temple of Enlightenment | complete | seeded | `acd6cbe4c31462d7` | exact | correct |  |
| Temple of Deceit | complete | seeded | `320cefe3c6309d63` | exact | correct |  |
| Zhalfirin Void | complete | seeded | `a41632303b478833` | exact | correct |  |
| Temple of Epiphany | complete | seeded | `946c9c1a3aab6aaa` | exact | correct |  |
| Temple of Malady | complete | seeded | `9555c69ac4e5a8c7` | exact | correct |  |
| Rumbling Sentry | complete | seeded | `d9040708734ed5a2` | exact | correct |  |
| Glider Kids | complete | seeded | `3df87ecfaf13fc97` | exact | correct |  |
| Chrome Cat | complete | seeded | `d9040708734ed5a2` | exact | correct |  |
| Temple of Malice | complete | seeded | `350a495aeabddd75` | exact | correct |  |
| Wall of Runes | complete | seeded | `bc5e1e279ce56eaf` | exact | correct |  |
| The Grey Havens | partial | seeded | `07f1174173ba0cef` | exact | correct | any-color-among-graveyard mana line correctly unmapped; legend rule flagged |
| Sentinel Totem | partial | seeded | `25663c63d350b563` | exact | correct | exile-all-graveyards activation correctly unmapped |
| Mana Geode | partial | seeded | `e7b69475564ed1ff` | exact | correct | gap: "{T}: Add one mana of any color." unmapped |
| Crystal Grotto | partial | seeded | `ecd82db34ec62a88` | exact | correct | gap: "{1}, {T}: Add one mana of any color." unmapped |
| Prison Realm | partial | seeded | `fd68f825616edf11` | exact | correct | first enters trigger (exile until leaves) correctly unmapped; scry trigger right |
| Voyager Glidecar | partial | seeded | `ed81e0acc129516b` | exact | correct | Vehicle animation and Crew correctly unmapped |
| Inquisitive Puppet | partial | seeded | `bb2093e3ea71be26` | exact | correct | exile-self token ability correctly unmapped |
| Grey Havens Navigator | partial | seeded | `b938ca9b21c6c0ad` | exact | correct | Flash not lowerable (cap.flash-and-timing-permissions) as expected |
| Haunt of the Dead Marshes | partial | seeded | `32d4c75d16f71a17` | exact | correct | graveyard return ability correctly unmapped |
| Rumble Arena | partial | seeded | `9f7eb46a82cb93bb` | exact | correct | Vigilance on noncreature land held as not_lowerable cap.type-changing; any-color mana line unmapped |

## `triggered.self-enters-exile-graveyard`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Angel of Finality | complete | all | `6b5c85160b5f3022` | exact | correct |  |
| Jirina, Dauntless General | partial | all | `7c157480e3aa9ce6` | exact | correct | sacrifice ability unmapped; legend rule flagged |
| Bojuka Bog | complete | all | `1b23284a1906e107` | exact | correct |  |
| Nautiloid Ship | partial | all | `7eb942c00b6c27b9` | exact | correct | Flying on Vehicle held not_lowerable cap.type-changing; damage trigger and Crew unmapped |

## `static.enters-tapped`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Scabland | complete | seeded | `9f2895af9b66c73a` | exact | correct | pain-land damage lowers to 1 damage to controller |
| Gruul Guildgate | complete | seeded | `900b659c73e59a62` | exact | correct |  |
| Zagoth Triome | complete | seeded | `481e402f87193feb` | exact | correct | land-type mana from Swamp Forest Island = B/G/U; reminder text skipped |
| Worn Powerstone | complete | seeded | `911f0b24200f5fb0` | exact | correct |  |
| Diregraf Ghoul | complete | seeded | `e533ac57b855c323` | exact | correct |  |
| Omashu City | complete | seeded | `5397f966f7660135` | exact | correct |  |
| Shambling Ghoul | complete | seeded | `e533ac57b855c323` | exact | correct |  |
| Frontier Bivouac | complete | seeded | `622c6e388f318207` | exact | correct |  |
| Canyon Slough | complete | seeded | `ad7d0754d194a4bd` | exact | correct |  |
| Rusted Sentinel | complete | seeded | `e533ac57b855c323` | exact | correct |  |
| Drifting Meadow | complete | seeded | `18d2fd64ff060f87` | exact | correct |  |
| Sunlit Marsh | complete | seeded | `187484e080834ef1` | exact | correct |  |
| New Benalia | complete | seeded | `43b89fa9e90b7623` | exact | correct |  |
| Rotting Legion | complete | seeded | `e533ac57b855c323` | exact | correct |  |
| Jungle Shrine | complete | seeded | `46dd649816a2e630` | exact | correct |  |
| Alpine Meadow | complete | seeded | `c332048860dd5338` | exact | correct | Snow supertype carries no reason; nothing on the card reads it |
| Foul Orchard | complete | seeded | `6caf69439223629c` | exact | correct |  |
| The Surgical Bay | complete | seeded | `0a055671f4fb6cf8` | exact | correct |  |
| Lorehold Campus | complete | seeded | `cc3cbba91a9de458` | exact | correct |  |
| Silverquill Campus | complete | seeded | `e8a061eacfdf857a` | exact | correct |  |
| The Autonomous Furnace | complete | seeded | `62b96d0e60387519` | exact | correct |  |
| Slagwoods Bridge | complete | seeded | `c8aad9cfd35c5c41` | exact | correct |  |
| Boros Guildgate | complete | seeded | `74f851fddb3fbff7` | exact | correct |  |
| Ice Tunnel | complete | seeded | `1dc7cb2780b7992f` | exact | correct | Snow supertype carries no reason; nothing on the card reads it |
| Tanglepool Bridge | complete | seeded | `d9e1b25f6f738240` | exact | correct |  |
| Subterranean Hangar | partial | seeded | `cb802bf73d421954` | exact | correct | storage-counter lines correctly unmapped |
| Jokulmorder | partial | seeded | `a518f82e26f34f37` | exact | correct | Trample not lowerable as expected; sacrifice/untap lines unmapped |
| Underground Mortuary | partial | seeded | `c14a319879b41d7e` | exact | correct | surveil trigger unmapped; keyword_facts_mismatch for Surveil is right |
| Restless Anchorage | partial | seeded | `f33f53ee2f363d0d` | exact | correct | manland and attack trigger unmapped |
| Immersturm Skullcairn | partial | seeded | `3d3a01d32d13110c` | exact | correct | sacrifice damage/discard ability unmapped |
| Raging Ravine | partial | seeded | `487f7189b7101f26` | exact | correct | manland activation unmapped |
| University Campus | partial | seeded | `e2ce6b2fe5921dd5` | exact | correct | "{4}, {T}: Surveil 1." unmapped (gap) |
| Bottomless Vault | partial | seeded | `15e765f9e8823332` | exact | correct | optional untap, upkeep storage, storage mana all unmapped |
| Cliffgate | partial | seeded | `466ca0cbd1f182de` | exact | correct | choose-color replacement and chosen-color mana unmapped |
| Looming Spires | partial | seeded | `f458a2876fb42b17` | exact | correct | targeted pump enters trigger unmapped |
| Sandsteppe Citadel | complete | staple/deck | `af558635563e6b85` | exact | correct |  |
| Cinder Barrens | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Forsaken Sanctuary | complete | staple/deck | `6ea6de02f313fc0e` | exact | correct |  |
| Bojuka Bog | complete | staple/deck | `1b23284a1906e107` | exact | correct |  |
| Crumbling Necropolis | complete | staple/deck | `1880ede52f900c13` | exact | correct |  |
| Idyllic Beachfront | complete | staple/deck | `3a7555915446dfa6` | exact | correct |  |
| Timeless Lotus | partial | staple/deck | `879f126d0351b77e` | exact | correct | self named by card name; WUBRG lowers to five fixed outputs; legend rule flagged |
| Ketria Triome | complete | staple/deck | `30e7196b83af1aba` | exact | correct |  |
| Opulent Palace | complete | staple/deck | `099853e29099e0b5` | exact | correct |  |
| Savage Lands | complete | staple/deck | `7310487e81880c96` | exact | correct |  |
| Azorius Chancery | partial | staple/deck | `bf85d30b5dabaca6` | exact | correct | bounce enters trigger unmapped (gap) |
| Urborg Volcano | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Mystic Monastery | complete | staple/deck | `18ca87c29151d89d` | exact | correct |  |
| Boros Garrison | partial | staple/deck | `cd0e076557a3fc9c` | exact | correct | bounce enters trigger unmapped (gap) |
| Scoured Barrens | partial | staple/deck | `344c4366e2744c96` | exact | correct | "you gain 1 life" enters trigger unmapped (gap) |
| Orzhov Guildgate | complete | staple/deck | `6ea6de02f313fc0e` | exact | correct |  |
| Akoum Refuge | partial | staple/deck | `88a6201d309eed91` | exact | correct | gain-life enters trigger unmapped (gap) |
| Bloodfell Caves | partial | staple/deck | `88a6201d309eed91` | exact | correct | gain-life enters trigger unmapped (gap) |
| Rakdos Carnarium | partial | staple/deck | `b02ca7a7db594b16` | exact | correct | bounce enters trigger unmapped (gap) |
| Rakdos Guildgate | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Contaminated Aquifer | complete | staple/deck | `1dc7cb2780b7992f` | exact | correct |  |
| Golgari Rot Farm | partial | staple/deck | `eeb075cb5d55d7ed` | exact | correct | bounce enters trigger unmapped (gap) |
| Path of Ancestry | partial | staple/deck | `b48de5c94123b1c0` | exact | correct | commander-identity mana plus scry rider unmapped |
| Stone Quarry | complete | staple/deck | `74f851fddb3fbff7` | exact | correct |  |
| Kabira Crossroads | partial | staple/deck | `3250a02afda3621f` | exact | correct | gain-2-life enters trigger unmapped (gap) |
| Arcane Sanctum | complete | staple/deck | `bcf5fc77c5bd7383` | exact | correct |  |
| Seaside Citadel | complete | staple/deck | `c577583ef33c7d90` | exact | correct |  |
| Nomad Outpost | complete | staple/deck | `4968e800988647f9` | exact | correct |  |
| Orzhov Basilica | partial | staple/deck | `c206836c3664d1a2` | exact | correct | bounce enters trigger unmapped (gap) |
| Wind-Scarred Crag | partial | staple/deck | `a5690d8e090ff4e8` | exact | correct | gain-life enters trigger unmapped (gap) |

## `static.enters-tapped-unless-control-subtype`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Castle Vantress | partial | all | `e11433441b98f5ab` | exact | correct | gap: "{2}{U}{U}, {T}: Scry 2." unmapped because activated.scry only takes Scry 1 |
| Archway of Innovation | partial | all | `875b8110d13baf5f` | exact | correct | improvise activation unmapped |
| Cori Mountain Monastery | partial | all | `41e73dbff351edb2` | exact | correct | Plains/Island named correctly; impulse-draw activation unmapped |
| Glacial Fortress | complete | all | `0ffbba5bd34aa530` | exact | correct |  |
| Castle Embereth | partial | all | `85ca221375a5a2a6` | exact | correct | team pump activation unmapped |
| Woodland Cemetery | complete | all | `d59997166f528600` | exact | correct |  |
| Hinterland Harbor | complete | all | `876735449d69c212` | exact | correct |  |
| Drowned Catacomb | complete | all | `bd17ee246a177244` | exact | correct |  |
| Castle Locthwain | partial | all | `ce9d64e93b1c0325` | exact | correct | draw-then-lose-life activation unmapped |
| Sulfur Falls | complete | all | `11c3a7e1f10a66b7` | exact | correct |  |
| Clifftop Retreat | complete | all | `ed87493e5efdbfbe` | exact | correct |  |
| Monumental Henge | partial | all | `b444cf550c6eae66` | exact | correct | look-at-five activation unmapped |
| Rootbound Crag | complete | all | `908411ddeaf715c4` | exact | correct |  |
| Sunpetal Grove | complete | all | `de022880b90a41fe` | exact | correct |  |
| Great Arashin City | partial | all | `382c6901604ce513` | exact | correct | Forest/Plains named correctly though it taps for {B}; token activation unmapped |
| Dalkovan Encampment | partial | all | `0ff6161e36e92272` | exact | correct | Swamp/Mountain named correctly though it taps for {W}; delayed token activation unmapped |
| Dragonskull Summit | complete | all | `bbd5d7476a12c7de` | exact | correct |  |
| Isolated Chapel | complete | all | `dcfcdef32c1cd0f1` | exact | correct |  |
| Spymaster's Vault | partial | all | `050a2fd93bdf9115` | exact | correct | connive activation unmapped |
| Arena of Glory | partial | all | `a751e8c083ce26d8` | exact | correct | exert mana ability unmapped |
| Kishla Village | partial | all | `303f1a79a2170497` | exact | correct | Island/Swamp named correctly though it taps for {G}; surveil activation unmapped |
| Mistrise Village | partial | all | `aeff400318e59509` | exact | correct | Mountain/Forest named correctly though it taps for {U}; uncounterable rider unmapped |
| Castle Garenbrig | partial | all | `ae6cc5c388f5d7a2` | exact | correct | restricted six-mana ability unmapped |
| Castle Ardenvale | partial | all | `27e6f35c77d67509` | exact | correct | token activation unmapped |
| Shifting Woodland | partial | all | `ae5280f4784abec5` | exact | correct | delirium copy activation unmapped |

## `static.enters-tapped-unless-basic-lands`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Vernal Fen | complete | all | `9a6d245cb05bd5d4` | exact | correct |  |
| Radiant Summit | complete | all | `5507344306cc3ec2` | exact | correct |  |
| Smoldering Marsh | complete | all | `e06d26626c263676` | exact | correct |  |
| Sunken Hollow | complete | all | `cd91a275df72d3a6` | exact | correct |  |
| Sodden Verdure | complete | all | `e592111882ec3ab0` | exact | correct |  |
| Eclipsed Steppe | complete | all | `5207badd97c9cc7e` | exact | correct |  |
| Cinder Glade | complete | all | `dec28f6be4ead7ab` | exact | correct |  |
| Scorched Geyser | complete | all | `348be8bdc2e5ee18` | exact | correct |  |
| Canopy Vista | complete | all | `a5d7eecbf5e2d2f7` | exact | correct |  |
| Prairie Stream | complete | all | `5f5b9248352dabfa` | exact | correct |  |

## `static.enters-tapped-unless-other-lands`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Deathcap Glade | complete | all | `f24d585a0edcd65a` | exact | correct |  |
| Shipwreck Marsh | complete | all | `caa687ae7dba7471` | exact | correct |  |
| The Unicomplex | partial | all | `8807c34a66a034ed` | exact | correct | "enters untapped" modal trigger unmapped |
| Deserted Beach | complete | all | `c1a76f6874c38b31` | exact | correct |  |
| Rockfall Vale | complete | all | `e364d19b41125ae1` | exact | correct |  |
| Ni'Var Science Academy | partial | all | `f168fe3d63292371` | exact | correct | "enters untapped" modal trigger unmapped |
| Stormcarved Coast | complete | all | `8ee693e6dd5ce1f4` | exact | correct |  |
| Haunted Ridge | complete | all | `9850ad8fd1791bd3` | exact | correct |  |
| Shattered Sanctum | complete | all | `7c1a1e5b2043f967` | exact | correct |  |
| Sundown Pass | complete | all | `4612686f2b836cef` | exact | correct |  |
| Federation Outpost | partial | all | `420f33b971e648e7` | exact | correct | "enters untapped" modal trigger unmapped |
| Overgrown Farmland | complete | all | `1b78bf2738a13259` | exact | correct |  |
| Quark's Bar | partial | all | `003f994e27efdbf5` | exact | correct | "enters untapped" modal trigger unmapped |
| Dreamroot Cascade | complete | all | `36c251742683c761` | exact | correct |  |
| Q Continuum | partial | all | `aa3f0fba9d8966d1` | exact | correct | "enters untapped" modal trigger unmapped |

## `static.enters-tapped-unless-opponents-lands`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Turbulent Wilderness | complete | all | `c2513e836980ec00` | exact | correct | opponents collectively, minLands 8; matches engine and hand-authored provider |
| Turbulent Wetlands | complete | all | `1db75ec62af2fdb3` | exact | correct |  |
| Turbulent Shore | complete | all | `425fc7420a9102d9` | exact | correct |  |
| Turbulent Fen | complete | all | `8c0342fc2f5a236f` | exact | correct |  |
| Turbulent Crater | complete | all | `38c4f86d27d4d2fc` | exact | correct |  |
| Turbulent Moor | complete | all | `c5c633fc70725d33` | exact | correct |  |
| Turbulent Steppe | complete | all | `a98490a407e716d6` | exact | correct |  |
| Turbulent Springs | complete | all | `a4d26bafbfedddf0` | exact | correct |  |

## `static.enters-pay-life-or-tapped`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Stomping Ground | complete | all | `a2d912249ddcf7b6` | exact | correct |  |
| Temple Garden | complete | all | `1942bf4cd92e52fd` | exact | correct |  |
| Breeding Pool | complete | all | `7b06dd6dd12e2675` | exact | correct |  |
| Sacred Foundry | complete | all | `a7abc1df72fa55b4` | exact | correct |  |
| Hallowed Fountain | complete | all | `08261c81985b86af` | exact | correct |  |
| Watery Grave | complete | all | `fe73113bdaeaaea9` | exact | correct |  |
| Blood Crypt | complete | all | `10776624ba05697f` | exact | correct |  |
| Godless Shrine | complete | all | `ac4bc7ff9fdb9f6d` | exact | correct |  |
| The Black Gate | partial | all | `bd032c4daeef1731` | exact | correct | pay 3 life read right; legend rule flagged; unblockable activation unmapped |
| Steam Vents | complete | all | `6d3442133573e7d2` | exact | correct |  |
| Overgrown Tomb | complete | all | `d1a441d3b95e6748` | exact | correct |  |

## `static.enters-reveal-or-tapped`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Game Trail | complete | all | `8c0241fea4c462ac` | exact | correct |  |
| Furycalm Snarl | complete | all | `06e2b3d6fe078edf` | exact | correct |  |
| Fortified Village | complete | all | `e20ddde1ad0e026f` | exact | correct |  |
| Port Town | complete | all | `e225230f997c7c15` | exact | correct |  |
| Frostboil Snarl | complete | all | `5c8423a7e4dac973` | exact | correct |  |
| Vineglimmer Snarl | complete | all | `afe69b1e44bf81a3` | exact | correct |  |
| Shineshadow Snarl | complete | all | `0851f2e39fe3d335` | exact | correct |  |
| Foreboding Ruins | complete | all | `b8eb66cb5b1abb49` | exact | correct |  |
| Choked Estuary | complete | all | `1d75744dffe2fdef` | exact | correct |  |
| Necroblossom Snarl | complete | all | `d9314f52296d042c` | exact | correct |  |

## `static.no-maximum-hand-size`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Curiosity Crafter | partial | all | `c569646048e8d792` | exact | correct | token combat-damage draw trigger unmapped |
| The Magic Mirror | partial | all | `d5fe707a2e9cc269` | exact | correct | per-card self cost reduction correctly not claimed by static.cost-reduction |
| Reliquary Tower | complete | all | `cefcacf8345cb8cd` | exact | correct |  |
| Thought Vessel | complete | all | `cefcacf8345cb8cd` | exact | correct |  |
| Library of Leng | partial | all | `caf08ad326f06086` | exact | correct | discard replacement unmapped |
| Triskaidekaphile | partial | all | `09f3938575932430` | exact | correct | alt-win upkeep trigger unmapped; {3}{U} draw lowered right |
| Body of Knowledge | partial | all | `6f54eb83bb353e18` | exact | correct | */* stats flagged cap.computed-amounts, no creature-stats claimed |
| Tishana, Voice of Thunder | partial | all | `de84a920299e6fd6` | exact | correct | */* stats flagged cap.computed-amounts; enters draw-per-creature unmapped |
| Nyssa of Traken | partial | all | `047f4890bc2e729a` | exact | correct | Doctor's companion not lowerable; Sonic Booster unmapped |
| Reed Richards, Smartest Man | partial | all | `74eeb0e2d17aeaa6` | exact | correct | draw replacement unmapped |
| Kruphix, God of Horizons | partial | all | `29f741c2da7f6def` | exact | correct | devotion non-creature clause and mana-retention unmapped; printed 4/7 stats kept |
| Venser's Journal | partial | all | `6a1ad314ec23d4a8` | exact | correct | upkeep life gain unmapped |
| Niv-Mizzet, Visionary | partial | all | `515641178e34906b` | exact | correct | noncombat-damage draw trigger unmapped |
| Nezahal, Primal Tide | partial | all | `740c2e785442db27` | exact | correct | can't-be-countered, opponent-cast draw, discard-three blink all unmapped |
| Decanter of Endless Water | partial | all | `933d7f64a2af06eb` | exact | correct | gap: any-color mana line unmapped |
| Ms. Marvel, Kamala Khan | partial | all | `cb6664801b04044f` | exact | correct | Embiggen Fist trigger unmapped |
| Vnwxt, Verbose Host | partial | all | `761e5583b09e8ee5` | exact | correct | Start your engines! and Max speed unmapped |
| Morska, Undersea Sleuth | partial | all | `cbe67b86239d0b46` | exact | correct | investigate and second-draw triggers unmapped |
| Spellbook | complete | all | `ecaf2433e85e398b` | exact | correct |  |
| Proft's Eidetic Memory | partial | all | `54c3247aa2e1179d` | exact | correct | self-named enters draw right; combat counters trigger unmapped |
| Graceful Adept | complete | all | `ecaf2433e85e398b` | exact | correct |  |

## `static.cost-reduction`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Etherium Sculptor | complete | all | `72306dc5e2e841f5` | exact | correct |  |
| Hero of Iroas | partial | all | `23b81b95eae0e897` | exact | correct | scope controller_aura_spells; Heroic unmapped |
| Shuri, Wakandan Inventor | partial | all | `c7339738837a0814` | exact | correct | copy activation unmapped |
| Type-03 Borg Vessel | partial | all | `91a42dbc371f98e5` | exact | correct | Station not lowerable; 7+ Flying and cast trigger unmapped |
| Foundry Inspector | complete | all | `72306dc5e2e841f5` | exact | correct |  |
| Transcendent Envoy | complete | all | `55535fad1dc70ce4` | exact | correct | scope controller_aura_spells generic 1 |
| Voyager Quickwelder | complete | all | `72306dc5e2e841f5` | exact | correct |  |
| Enthusiastic Mechanaut | complete | all | `bba77bf62d27f4ee` | exact | correct |  |

## `static.untap-artifacts-each-untap`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Unwinding Clock | complete | all | `556a21d5d6f3d452` | exact | correct | controller's artifacts, each other player's untap step |

## `characteristic.land-type-mana`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Indatha Triome | complete | seeded | `499b8c7af71f9144` | exact | correct |  |
| Sheltered Thicket | complete | seeded | `e443bb90e8709153` | exact | correct |  |
| Idyllic Beachfront | complete | seeded | `3a7555915446dfa6` | exact | correct |  |
| Rain-Slicked Copse | complete | seeded | `f0d4c64bbd1d224a` | exact | correct |  |
| Ketria Triome | complete | seeded | `30e7196b83af1aba` | exact | correct |  |
| Geothermal Bog | complete | seeded | `7c047a24d5626985` | exact | correct |  |
| Temple Garden | complete | seeded | `1942bf4cd92e52fd` | exact | correct |  |
| Umbral Expanse | complete | seeded | `83a27ccae668aff6` | exact | correct |  |
| Sunlit Marsh | complete | seeded | `187484e080834ef1` | exact | correct |  |
| Tropical Island | complete | seeded | `d32acc64d4a87918` | exact | correct |  |
| Turbulent Wetlands | complete | seeded | `1db75ec62af2fdb3` | exact | correct |  |
| Eclipsed Steppe | complete | seeded | `5207badd97c9cc7e` | exact | correct |  |
| Raffine's Tower | complete | seeded | `77ccd465cb2c500c` | exact | correct |  |
| Vernal Fen | complete | seeded | `9a6d245cb05bd5d4` | exact | correct |  |
| Radiant Summit | complete | seeded | `5507344306cc3ec2` | exact | correct |  |
| Zagoth Triome | complete | seeded | `481e402f87193feb` | exact | correct |  |
| Canopy Vista | complete | seeded | `a5d7eecbf5e2d2f7` | exact | correct |  |
| Ziatora's Proving Ground | complete | seeded | `81cf9b3e2956f66a` | exact | correct |  |
| Snowfield Sinkhole | complete | seeded | `187484e080834ef1` | exact | correct |  |
| Scorched Geyser | complete | seeded | `348be8bdc2e5ee18` | exact | correct |  |
| Underground Sea | complete | seeded | `4e4aeef136e26881` | exact | correct |  |
| Turbulent Steppe | complete | seeded | `a98490a407e716d6` | exact | correct |  |
| Sunken Hollow | complete | seeded | `cd91a275df72d3a6` | exact | correct |  |
| Irrigated Farmland | complete | seeded | `c1a1788b31e32586` | exact | correct |  |
| Bayou | complete | seeded | `526a570441932ff8` | exact | correct |  |
| Moonring Island | partial | seeded | `1b1900fac80cdf6b` | exact | correct |  |
| Gingerbread Cabin | partial | seeded | `631f7a16ae116158` | exact | correct | Food keyword mismatch and two unmapped lines are the right reasons |
| Dryad Arbor | partial | seeded | `81ab1fe860f7614b` | exact | correct | land-type-mana G on a Land Creature is right; land-card correctly withheld, card_shape and card_type:Land blockers are right |
| Commercial District | partial | seeded | `fa07c495989de852` | exact | correct | surveil ETB unmapped; keyword_facts_mismatch follows |
| Undercity Sewers | partial | seeded | `51e932487240df91` | exact | correct | surveil ETB unmapped; keyword_facts_mismatch follows |
| Sapseep Forest | partial | seeded | `abdd8b0d5d71cc98` | exact | correct |  |
| Witch's Cottage | partial | seeded | `b80f5f4973076e37` | exact | correct |  |
| Raucous Theater | partial | seeded | `8cc23c0a70538123` | exact | correct | surveil ETB unmapped; keyword_facts_mismatch follows |
| Thundering Falls | partial | seeded | `d1bbdeebeeee3c96` | exact | correct | surveil ETB unmapped; keyword_facts_mismatch follows |
| Underground Mortuary | partial | seeded | `c14a319879b41d7e` | exact | correct | surveil ETB unmapped; keyword_facts_mismatch follows |
| Blood Crypt | complete | staple/deck | `10776624ba05697f` | exact | correct |  |
| Godless Shrine | complete | staple/deck | `ac4bc7ff9fdb9f6d` | exact | correct |  |
| Sacred Foundry | complete | staple/deck | `a7abc1df72fa55b4` | exact | correct |  |
| Prairie Stream | complete | staple/deck | `5f5b9248352dabfa` | exact | correct |  |
| Watery Grave | complete | staple/deck | `fe73113bdaeaaea9` | exact | correct |  |
| Murmuring Bosk | partial | staple/deck | `4355fea0819e0a74` | exact | correct | Forest type gives {T}: Add {G} beside the printed {T}: Add {W} or {B} with 1 damage to you; land-card shape right; only reason is the unmapped Treefolk reveal line |
| Steam Vents | complete | staple/deck | `6d3442133573e7d2` | exact | correct |  |
| Breeding Pool | complete | staple/deck | `7b06dd6dd12e2675` | exact | correct |  |
| Contaminated Aquifer | complete | staple/deck | `1dc7cb2780b7992f` | exact | correct |  |
| Overgrown Tomb | complete | staple/deck | `d1a441d3b95e6748` | exact | correct |  |
| Stomping Ground | complete | staple/deck | `a2d912249ddcf7b6` | exact | correct |  |
| Hallowed Fountain | complete | staple/deck | `08261c81985b86af` | exact | correct |  |
| Smoldering Marsh | complete | staple/deck | `e06d26626c263676` | exact | correct |  |
| Cinder Glade | complete | staple/deck | `dec28f6be4ead7ab` | exact | correct |  |

## `characteristic.land-card`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Indatha Triome | complete | seeded | `499b8c7af71f9144` | exact | correct |  |
| Idyllic Beachfront | complete | seeded | `3a7555915446dfa6` | exact | correct |  |
| Guadosalam, Farplane Gateway | complete | seeded | `714210510a0ca793` | exact | correct |  |
| Skybridge Towers | complete | seeded | `62d7d7d9c22519c4` | exact | correct |  |
| Dragonskull Summit | complete | seeded | `bbd5d7476a12c7de` | exact | correct |  |
| Ziatora's Proving Ground | complete | seeded | `81cf9b3e2956f66a` | exact | correct |  |
| Eclipsed Steppe | complete | seeded | `5207badd97c9cc7e` | exact | correct |  |
| Shivan Oasis | complete | seeded | `900b659c73e59a62` | exact | correct |  |
| Overgrown Tomb | complete | seeded | `d1a441d3b95e6748` | exact | correct |  |
| Snowfield Sinkhole | complete | seeded | `187484e080834ef1` | exact | correct |  |
| Thornglint Bridge | complete | seeded | `bb644b3230e5815d` | exact | correct | Artifact Land is allowed by the land-card predicate (design Decision 4) |
| Horizon Canopy | complete | seeded | `b0bfaa7fafde4128` | exact | correct |  |
| Arcane Sanctum | complete | seeded | `bcf5fc77c5bd7383` | exact | correct |  |
| Racers' Ring | complete | seeded | `b1cfe107f86bf2cc` | exact | correct |  |
| Simic Guildgate | complete | seeded | `714210510a0ca793` | exact | correct |  |
| Remote Isle | complete | seeded | `6b9db6826b16da23` | exact | correct |  |
| Nurturing Peatland | complete | seeded | `481e6a8f57bd6606` | exact | correct |  |
| Foreboding Ruins | complete | seeded | `b8eb66cb5b1abb49` | exact | correct |  |
| Volcanic Island | complete | seeded | `aefb088cfb9b3f7a` | exact | correct |  |
| Scabland | complete | seeded | `9f2895af9b66c73a` | exact | correct |  |
| Shivan Reef | complete | seeded | `010abee29a12f422` | exact | correct |  |
| Polluted Mire | complete | seeded | `34dc6242f31e9831` | exact | correct |  |
| Contaminated Aquifer | complete | seeded | `1dc7cb2780b7992f` | exact | correct |  |
| Tundra | complete | seeded | `6f6b5b6080f94c83` | exact | correct |  |
| Sundown Pass | complete | seeded | `4612686f2b836cef` | exact | correct |  |
| Hobbit Hole | partial | seeded | `f86562097f834d6c` | exact | correct | Halflingcycling unmapped; keyword_facts_mismatch follows |
| Golgari Rot Farm | partial | seeded | `eeb075cb5d55d7ed` | exact | correct |  |
| Scrying Sheets | partial | seeded | `b33c800ad9de4639` | exact | correct |  |
| Rocky Roads | partial | seeded | `9deb6193df49c52b` | exact | correct |  |
| Teetering Peaks | partial | seeded | `335aff4d4875c9fe` | exact | correct |  |
| Tranquil Thicket | partial | seeded | `0addb7649a0ebfd2` | exact | correct | lowering_rejected is the right blocker: hand-zone activation cost must be generic-only, so Cycling {G} is refused by the schema (coverage gap) |
| Diamond City | partial | seeded | `5dbb380a858caaad` | exact | correct |  |
| Lush Oasis | partial | seeded | `c0fce0a71e32d3bf` | exact | correct |  |
| Urza's Power Plant | partial | seeded | `33ef954db8499913` | exact | correct | whole mana line unmapped; land-card shape only |
| Molten Slagheap | partial | seeded | `de4baea25fad2f21` | exact | correct |  |
| Haven of the Spirit Dragon | partial | staple/deck | `574caa61af82d6fb` | exact | correct |  |
| Savage Lands | complete | staple/deck | `7310487e81880c96` | exact | correct |  |
| Caves of Koilos | complete | staple/deck | `bcb735eaab9b1ea7` | exact | correct |  |
| Vivid Creek | partial | staple/deck | `c35eb625f4ca9eb8` | exact | correct |  |
| Orzhov Basilica | partial | staple/deck | `c206836c3664d1a2` | exact | correct |  |
| Skycloud Expanse | complete | staple/deck | `e6cda9e94fa95670` | exact | correct |  |
| Boros Garrison | partial | staple/deck | `cd0e076557a3fc9c` | exact | correct |  |
| Nomad Outpost | complete | staple/deck | `4968e800988647f9` | exact | correct |  |
| Urborg Volcano | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Prairie Stream | complete | staple/deck | `5f5b9248352dabfa` | exact | correct |  |
| Mystic Monastery | complete | staple/deck | `18ca87c29151d89d` | exact | correct |  |
| Sulfur Falls | complete | staple/deck | `11c3a7e1f10a66b7` | exact | correct |  |
| Shineshadow Snarl | complete | staple/deck | `0851f2e39fe3d335` | exact | correct | reveal Plains or Swamp, else enters tapped; tap for W or B |
| Seaside Citadel | complete | staple/deck | `c577583ef33c7d90` | exact | correct |  |
| Underground River | complete | staple/deck | `0e4fb3283fa2ef5d` | exact | correct |  |
| Wind-Scarred Crag | partial | staple/deck | `a5690d8e090ff4e8` | exact | correct |  |
| Zagoth Triome | complete | staple/deck | `481e402f87193feb` | exact | correct |  |
| Blood Crypt | complete | staple/deck | `10776624ba05697f` | exact | correct |  |
| Woodland Cemetery | complete | staple/deck | `d59997166f528600` | exact | correct |  |
| Drowned Catacomb | complete | staple/deck | `bd17ee246a177244` | exact | correct |  |
| Sunlit Marsh | complete | staple/deck | `187484e080834ef1` | exact | correct | land-type-mana W or B in type-line order |
| Ash Barrens | partial | staple/deck | `3b3857de9a47ce8f` | exact | correct | Basic landcycling unmapped; keyword_facts_mismatch follows |
| Watery Grave | complete | staple/deck | `fe73113bdaeaaea9` | exact | correct |  |
| Hinterland Harbor | complete | staple/deck | `876735449d69c212` | exact | correct |  |
| Dreadship Reef | partial | staple/deck | `387671d89da96e40` | exact | correct |  |
| Opal Palace | partial | staple/deck | `5260cb1c24e9ff33` | exact | correct |  |
| Sacred Foundry | complete | staple/deck | `a7abc1df72fa55b4` | exact | correct |  |
| Scoured Barrens | partial | staple/deck | `344c4366e2744c96` | exact | correct |  |
| Crucible of the Spirit Dragon | partial | staple/deck | `dbfb7ede4d34cb81` | exact | correct |  |
| Demolition Field | partial | staple/deck | `120613ec8229cb0e` | exact | correct |  |
| Rakdos Guildgate | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Temple of the False God | complete | staple/deck | `f8ed7e202ab06cc5` | exact | correct | {C}{C} with a five-or-more-lands activation condition is right |
| Jungle Shrine | complete | staple/deck | `46dd649816a2e630` | exact | correct |  |
| Crumbling Necropolis | complete | staple/deck | `1880ede52f900c13` | exact | correct |  |
| Darkwater Catacombs | complete | staple/deck | `5bca19a43240dfbb` | exact | correct |  |
| Opulent Palace | complete | staple/deck | `099853e29099e0b5` | exact | correct |  |
| Sunken Ruins | complete | staple/deck | `1343af19afaeafe6` | exact | correct | hybrid {U/B} cost expands to 6 mana abilities (accepted behaviour) |
| Breeding Pool | complete | staple/deck | `7b06dd6dd12e2675` | exact | correct |  |
| Kabira Crossroads | partial | staple/deck | `3250a02afda3621f` | exact | correct |  |
| Azorius Chancery | partial | staple/deck | `bf85d30b5dabaca6` | exact | correct |  |
| Scavenger Grounds | partial | staple/deck | `b7ed9fc6d7c99fc4` | exact | correct |  |
| Stomping Ground | complete | staple/deck | `a2d912249ddcf7b6` | exact | correct |  |
| Rootbound Crag | complete | staple/deck | `908411ddeaf715c4` | exact | correct |  |
| Frontier Bivouac | complete | staple/deck | `622c6e388f318207` | exact | correct |  |
| Command Tower | complete | staple/deck | `8d0da84c208d94eb` | exact | correct |  |
| Akoum Refuge | partial | staple/deck | `88a6201d309eed91` | exact | correct |  |
| Boros Guildgate | complete | staple/deck | `74f851fddb3fbff7` | exact | correct |  |
| Battlefield Forge | complete | staple/deck | `cb3d0c6cbdd5ef1a` | exact | correct |  |
| Path of Ancestry | partial | staple/deck | `b48de5c94123b1c0` | exact | correct | commander-identity line with scry rider unmapped; keyword_facts_mismatch follows |
| Steam Vents | complete | staple/deck | `6d3442133573e7d2` | exact | correct |  |
| Exotic Orchard | complete | staple/deck | `ac6b788fd70b796a` | exact | correct |  |
| Cinder Glade | complete | staple/deck | `dec28f6be4ead7ab` | exact | correct |  |
| Smoldering Marsh | complete | staple/deck | `e06d26626c263676` | exact | correct |  |
| Choked Estuary | complete | staple/deck | `1d75744dffe2fdef` | exact | correct |  |
| Bloodfell Caves | partial | staple/deck | `88a6201d309eed91` | exact | correct |  |
| Port Town | complete | staple/deck | `e225230f997c7c15` | exact | correct |  |
| Fetid Heath | complete | staple/deck | `18b12c7c5713c664` | exact | correct | hybrid {W/B} cost expands to six mana abilities, one per cost color and output group (accepted behaviour) |
| Vivid Marsh | partial | staple/deck | `2d0e7a4229943652` | exact | correct |  |
| Evolving Wilds | complete | staple/deck | `5941e9d9a3fb441d` | exact | correct |  |
| Reliquary Tower | complete | staple/deck | `cefcacf8345cb8cd` | exact | correct | no-maximum-hand-size metadata record is accepted behaviour |
| Desolate Mire | complete | staple/deck | `10e6055470421ace` | exact | correct | {1},{T} adds W and B together |
| Murmuring Bosk | partial | staple/deck | `4355fea0819e0a74` | exact | correct | Forest type gives {T}: Add {G} beside the printed {T}: Add {W} or {B} with 1 damage to you; land-card shape right; only reason is the unmapped Treefolk reveal line |
| Temple Garden | complete | staple/deck | `1942bf4cd92e52fd` | exact | correct |  |
| Glacial Fortress | complete | staple/deck | `0ffbba5bd34aa530` | exact | correct |  |
| Bojuka Bog | complete | staple/deck | `1b23284a1906e107` | exact | correct |  |
| Sandsteppe Citadel | complete | staple/deck | `af558635563e6b85` | exact | correct |  |
| Cinder Barrens | complete | staple/deck | `7fb5bfa6cc6f8965` | exact | correct |  |
| Vivid Crag | partial | staple/deck | `50e51b4ea5b5b446` | exact | correct |  |
| Vivid Grove | partial | staple/deck | `a4b8e20216fd56b7` | exact | correct |  |
| Llanowar Wastes | complete | staple/deck | `2f9b49fa2d809d7a` | exact | correct |  |
| Stone Quarry | complete | staple/deck | `74f851fddb3fbff7` | exact | correct |  |
| Godless Shrine | complete | staple/deck | `ac4bc7ff9fdb9f6d` | exact | correct |  |
| Clifftop Retreat | complete | staple/deck | `ed87493e5efdbfbe` | exact | correct |  |
| Rakdos Carnarium | partial | staple/deck | `b02ca7a7db594b16` | exact | correct |  |
| Orzhov Guildgate | complete | staple/deck | `6ea6de02f313fc0e` | exact | correct |  |
| Canopy Vista | complete | staple/deck | `a5d7eecbf5e2d2f7` | exact | correct |  |
| Hallowed Fountain | complete | staple/deck | `08261c81985b86af` | exact | correct |  |
| Isolated Chapel | complete | staple/deck | `dcfcdef32c1cd0f1` | exact | correct |  |
| Terramorphic Expanse | complete | staple/deck | `5941e9d9a3fb441d` | exact | correct | tap, sacrifice: basic land onto the battlefield tapped, then shuffle |
| Vivid Meadow | partial | staple/deck | `687b89d0998a5aec` | exact | correct |  |
| Sungrass Prairie | complete | staple/deck | `0de907bf724e5890` | exact | correct |  |
| Ketria Triome | complete | staple/deck | `30e7196b83af1aba` | exact | correct |  |
| Sunken Hollow | complete | staple/deck | `cd91a275df72d3a6` | exact | correct |  |
| Forsaken Sanctuary | complete | staple/deck | `6ea6de02f313fc0e` | exact | correct |  |

## `spell.destroy-target`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Murder | complete | seeded | `92f16881fcad7601` | exact | correct |  |
| Eviscerate | complete | seeded | `92f16881fcad7601` | exact | correct |  |
| Bilbo's Deadly Slice | complete | seeded | `92f16881fcad7601` | exact | correct |  |
| Fracture | complete | seeded | `6cb393fd10ff09a7` | exact | correct |  |
| Impale | complete | seeded | `92f16881fcad7601` | exact | correct |  |
| Fell | complete | seeded | `92f16881fcad7601` | exact | correct |  |
| Deadly Visit | partial | seeded | `e4db518900082164` | exact | correct |  |
| Dragon's Prey | partial | seeded | `992c82dc5d9eaaab` | exact | correct |  |
| Vote Out | partial | seeded | `d8e82a73df812c25` | exact | correct |  |
| Unholy Hunger | partial | seeded | `e6fad7f477848dec` | exact | correct |  |
| Lethal Sting | partial | seeded | `da29e7685cc1179c` | exact | correct |  |
| Mutual Destruction | partial | seeded | `e7ce12f833f2594f` | exact | correct |  |
| Deadly Precision | partial | seeded | `08403fdc5105f4e4` | exact | correct |  |
| Final Payment | partial | seeded | `7ef39543b9cd0d7e` | exact | correct |  |
| Murderous Cut | partial | seeded | `45c4a18281ccae92` | exact | correct |  |
| Foolish Fate | partial | seeded | `f113ca7dd49a2cf9` | exact | correct | Infusion rider (target's controller loses 3 life) correctly left unmapped rather than folded into the destroy record. |

## `spell.destroy-target-lose-life`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Infernal Grasp | complete | all | `f5b217b98790557b` | exact | correct |  |

## `spell.exile-target`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Hawkeye's Shot | partial | all | `78ee14c9866bc704` | exact | correct |  |
| Unmake | complete | all | `215846adba58ffa0` | exact | correct | Complete and correct; tier not_supported only because the generated scenario cannot pay hybrid {W/B} mana (scenario_cost_unpayable). |
| Rite of Oblivion | partial | all | `7efb5449610cdf1a` | exact | correct |  |
| Bogslither's Embrace | partial | all | `adfeeccf1877c527` | exact | correct |  |
| Quicksand Whirlpool | partial | all | `53c90323d49baea5` | exact | correct |  |
| Oblivion Strike | partial | all | `fb6195923118d4ec` | exact | correct |  |
| Final Reward | complete | all | `215846adba58ffa0` | exact | correct |  |
| Final Death | complete | all | `215846adba58ffa0` | exact | correct |  |
| Banish from Edoras | partial | all | `78ee14c9866bc704` | exact | correct |  |
| Deadly Rollick | partial | all | `b455c604a696f55d` | exact | correct |  |
| Final Vengeance | partial | all | `7797a99a135b7acc` | exact | correct |  |
| Utter End | complete | all | `094a3302c53f6a63` | exact | correct |  |
| Astral Confrontation | partial | all | `23d240ef5b311c77` | exact | correct |  |
| Gaze of Justice | partial | all | `fb69d83545098d4b` | exact | correct |  |
| Vanish into Eternity | partial | all | `ef6bc881d572a191` | exact | correct |  |
| Wander Off | complete | all | `215846adba58ffa0` | exact | correct |  |

## `spell.exile-target-lose-life`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Anguished Unmaking | complete | all | `dfce5375bdfdcc32` | exact | correct |  |

## `spell.exile-creature-controller-gains-life`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Swords to Plowshares | complete | all | `4c55459652178f80` | exact | correct |  |

## `spell.counter-target-spell`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Cancel | complete | seeded | `0ebb544b675135b1` | exact | correct |  |
| Dismiss | complete | seeded | `2d1d4838d6d55930` | exact | correct |  |
| Contradict | complete | seeded | `2d1d4838d6d55930` | exact | correct |  |
| Counterspell | complete | seeded | `0ebb544b675135b1` | exact | correct |  |
| Neutralize | complete | seeded | `fcbf0f521a667845` | exact | correct |  |
| Ice Out | partial | seeded | `c855633882b5c78b` | exact | correct |  |
| Abjure | partial | seeded | `8239d666311a96c6` | exact | correct |  |
| Stoic Rebuttal | partial | seeded | `dab7be31d5750e02` | exact | correct |  |
| Sinister Sabotage | partial | seeded | `373fe91519615e98` | exact | correct |  |
| Dash Hopes | partial | seeded | `6d06a79131f402b4` | exact | correct | Self-counter cast trigger correctly left unmapped; only the plain counter sentence is read. |
| Wizard's Retort | partial | seeded | `162d7b5de76f9670` | exact | correct |  |
| Disruption Protocol | partial | seeded | `33d83c7cba004c69` | exact | correct |  |
| Controvert | partial | seeded | `5bfa9d50577fac18` | exact | correct |  |
| Forceful Denial | partial | seeded | `e2afd37643a5246e` | exact | correct |  |
| Foil | partial | seeded | `df68b8b176465e07` | exact | correct |  |
| Force of Will | partial | staple/deck | `4c34aa4d0787f60e` | exact | correct |  |

## `spell.damage-any-target`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Volcanic Hammer | complete | seeded | `8cb0454fc5362005` | exact | correct |  |
| Shock | complete | seeded | `16e2e48db7d83f9b` | exact | correct |  |
| Hornet Sting | complete | seeded | `d71311a3e05ba323` | exact | correct |  |
| Lightning Blast | complete | seeded | `f5e1774a2f0dc6ca` | exact | correct |  |
| Cinder Storm | complete | seeded | `64c9815b275e8486` | exact | correct |  |
| Unfriendly Fire | complete | seeded | `ad51f5a183b6dafe` | exact | correct |  |
| Ember Shot | complete | seeded | `143cac5d8433635b` | exact | correct |  |
| Playful Shove | complete | seeded | `84a6d539aef3d474` | exact | correct |  |
| Scorching Spear | complete | seeded | `97893a3d6efae682` | exact | correct |  |
| Explosive Impact | complete | seeded | `a4c458ce3cae45bd` | exact | correct |  |
| Lightning Strike | complete | seeded | `bbccde0855d6019c` | exact | correct |  |
| Flame Lash | complete | seeded | `589e515ff5470228` | exact | correct |  |
| Gin'tak Charge | complete | seeded | `7f48f322cbe1928f` | exact | correct |  |
| Fire Ambush | complete | seeded | `5a1b3805aef2a594` | exact | correct |  |
| Lightning Bolt | complete | seeded | `1d5f95cae694f03f` | exact | correct |  |
| Searing Spear | complete | seeded | `badbccd7ab2e4faf` | exact | correct |  |
| Cleansing Screech | complete | seeded | `2bf7e43e268761a7` | exact | correct |  |
| Zuko's Offense | complete | seeded | `b20b9b4e2ea0683f` | exact | correct |  |
| Unyaro Bee Sting | complete | seeded | `b3c4c980f0a89e21` | exact | correct |  |
| Bee Sting | complete | seeded | `24e6f6f5472850f3` | exact | correct |  |
| Precision Bolt | complete | seeded | `5ae4580f481350ca` | exact | correct |  |
| Open Fire | complete | seeded | `f27cb28c04048c61` | exact | correct |  |
| Zap | complete | seeded | `de960f54ffa89bcd` | exact | correct |  |
| Searing Wind | complete | seeded | `8616888ff2b2796a` | exact | correct |  |
| Gut Shot | complete | seeded | `a8947cf9596502dc` | exact | correct | Complete and correct; tier not_supported only because the generated scenario cannot pay Phyrexian {R/P} mana (scenario_cost_unpayable). |
| Guerrilla Tactics | partial | seeded | `3bd21b350d0b2b75` | exact | correct |  |
| Puncture Blast | partial | seeded | `fdeebf0b254be129` | exact | correct | Damage record carries no wither, but the keyword:wither not_lowerable reason keeps the card Partial, so nothing is silently narrowed. |
| Shard Volley | partial | seeded | `ee31bd234330af52` | exact | correct |  |
| Burn Trail | partial | seeded | `c427c7e866b53623` | exact | correct |  |
| Blaze | partial | seeded | `d99dc5349d26ddc6` | exact | correct |  |
| Geistflame | partial | seeded | `9ebd9e6e7cab3f3e` | exact | correct |  |
| Lava Dart | partial | seeded | `92ac0c0bb2f8bb95` | exact | correct |  |
| Hammer of Bogardan | partial | seeded | `2e6c3c140bdab950` | exact | correct |  |
| Skewer the Critics | partial | seeded | `732ba0db04da0565` | exact | correct |  |
| Moonrager's Slash | partial | seeded | `9585abcdc294ec84` | exact | correct |  |

## `spell.draw`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Tidings | complete | seeded | `083e1033e4b1079c` | exact | correct |  |
| Contradict | complete | seeded | `2d1d4838d6d55930` | exact | correct |  |
| Divination | complete | seeded | `c04d2159647f3c7c` | exact | correct |  |
| Harmonize | complete | seeded | `6421d26553138ace` | exact | correct |  |
| Jace's Ingenuity | complete | seeded | `6421d26553138ace` | exact | correct |  |
| Zap | complete | seeded | `de960f54ffa89bcd` | exact | correct |  |
| Concentrate | complete | seeded | `6421d26553138ace` | exact | correct |  |
| Counsel of the Soratami | complete | seeded | `c04d2159647f3c7c` | exact | correct |  |
| Quick Study | complete | seeded | `c04d2159647f3c7c` | exact | correct |  |
| Touch of Brilliance | complete | seeded | `c04d2159647f3c7c` | exact | correct |  |
| Boon of the Wish-Giver | complete | seeded | `3b92ad567d7bbcf6` | exact | correct |  |
| Brilliant Plan | complete | seeded | `6421d26553138ace` | exact | correct |  |
| Reach Through Mists | complete | seeded | `f797b2bef7514ee9` | exact | correct |  |
| Dismiss | complete | seeded | `2d1d4838d6d55930` | exact | correct |  |
| Playful Shove | complete | seeded | `84a6d539aef3d474` | exact | correct |  |
| Ember Shot | complete | seeded | `143cac5d8433635b` | exact | correct |  |
| Weave Fate | complete | seeded | `c04d2159647f3c7c` | exact | correct |  |
| Evermind | partial | seeded | `c180028abd19ff73` | exact | correct |  |
| Leap | partial | seeded | `59664ca25ccf935b` | exact | correct |  |
| Due Respect | partial | seeded | `04a9f450573a933d` | exact | correct |  |
| Lace with Moonglove | partial | seeded | `9f544d3d70443f51` | exact | correct |  |
| Illusion of Choice | partial | seeded | `9eaff2f546bd10ca` | exact | correct |  |
| Might of the Meek | partial | seeded | `f8a969a3466ddec4` | exact | correct |  |
| Argent Mutation | partial | seeded | `39d42621d340c6bf` | exact | correct |  |
| Seize the Secrets | partial | seeded | `2e0e70d480e7df7e` | exact | correct |  |
| Last Caress | partial | seeded | `63ecaa3cecadddd3` | exact | correct |  |
| Startle | partial | seeded | `7a9e0d5b285d1680` | exact | correct |  |
| Ponder | partial | staple/deck | `b9bba8dbe4702767` | exact | correct |  |
| Into the Story | partial | staple/deck | `301e76fb4d833266` | exact | correct |  |
| Treasure Cruise | partial | staple/deck | `dd2ce6ac910b7e57` | exact | correct |  |
| Explore | partial | staple/deck | `0772b9eaabae9ad3` | exact | correct |  |
| Village Rites | partial | staple/deck | `268a3bff080b6cef` | exact | correct |  |
| Thrill of Possibility | partial | staple/deck | `a091518e29b11622` | exact | correct |  |
| Opt | partial | staple/deck | `7169216feb029284` | exact | correct |  |

## `spell.draw-lose-life`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Rage into the Valley | partial | all | `f78ad65ba2481c8f` | exact | correct |  |
| Decode Transmissions | partial | all | `61e25dfba5ca3263` | exact | correct | Base draw-and-lose reading is right; the Void replacement line is correctly unmapped. |
| Plumb the Forbidden | partial | all | `bb8964ee5bf7f66c` | exact | correct |  |
| Night's Whisper | complete | all | `21f3328a792e350b` | exact | correct |  |
| Visions of Villainy | partial | all | `92dccc8a2de36c54` | exact | correct |  |
| Ambition's Cost | complete | all | `6b2e317daaf43a32` | exact | correct |  |

## `spell.you-and-target-opponent-draw`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Secret Rendezvous | complete | all | `22f488360fcf4839` | exact | correct |  |

## `spell.target-player-draws-x`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Stroke of Genius | complete | all | `57223d16b701ed8b` | exact | correct |  |
| Inspiration | partial | all | `f5e1ebdd6928e8b8` | exact | correct | Tree reads the fixed draw right; the schema accepts a target_player draw only with X, so it surfaces as lowering_rejected (no detail names why). |
| Ancestral Vision | partial | all | `180d43ab1a10bf6b` | exact | correct | Fixed-amount target-player draw would also hit lowering_rejected once suspend and no-cost shape are read. |
| Opportunity | partial | all | `f893f332a97b2e62` | exact | correct | Tree reads the fixed draw right; the schema accepts a target_player draw only with X, so it surfaces as lowering_rejected (no detail names why). |
| Overflowing Insight | partial | all | `1db015e4fbfc6227` | exact | correct | Tree reads the fixed draw right; the schema accepts a target_player draw only with X, so it surfaces as lowering_rejected (no detail names why). |
| Braingeyser | complete | all | `57223d16b701ed8b` | exact | correct |  |
| Path of the Enigma | partial | all | `b5464d717e87d82c` | exact | correct | Fixed-amount target-player draw would also hit lowering_rejected once the vote line is read. |
| Deep Analysis | partial | all | `30e058dca47bcaf0` | exact | correct | Fixed-amount target-player draw would also hit lowering_rejected once the flashback line is read. |
| Comparative Analysis | partial | all | `fb958cb7b8583941` | exact | correct | Fixed-amount target-player draw would also hit lowering_rejected once the surge line is read. |

## `spell.destroy-all-creatures`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Sublime Exhalation | partial | all | `b634f693cb704217` | exact | correct |  |
| Day of Judgment | complete | all | `9b57439f2fa534a5` | exact | correct |  |
| Localized Destruction | partial | all | `912724527bd495e1` | exact | correct |  |
| Doomskar | partial | all | `d8a6ed083bff6bfb` | exact | correct |  |
| Vanquish the Horde | partial | all | `29aa18b4884b6a2e` | exact | correct |  |
| Game Over | partial | all | `fcc7952e68a2a85c` | exact | correct |  |
| Sunscour | partial | all | `a3ea2614e0a4dc20` | exact | correct |  |
| Supreme Verdict | partial | all | `1612ae0c9624e3f0` | exact | correct |  |

## `spell.destroy-all-creatures-gain-life`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Fumigate | complete | all | `ba2d2c5065f183dd` | exact | correct |  |
| Avenge | partial | all | `f72913703e34da79` | exact | correct |  |

## `spell.destroy-unenchanted-creatures`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Winds of Rath | complete | all | `50e6083a2bb6f012` | exact | correct |  |

## `spell.damage-each-creature-by-count`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Chain Reaction | complete | all | `7e5eed2f7679fbb4` | exact | correct |  |

## `spell.search-land-subtype`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Nature's Lore | complete | all | `a4e40159c4dd6f09` | exact | correct |  |
| Three Visits | complete | all | `a23bf33c6e3659ef` | exact | correct |  |

## `characteristic.spell-card`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Cinder Storm | complete | seeded | `64c9815b275e8486` | exact | correct |  |
| Quick Study | complete | seeded | `c04d2159647f3c7c` | exact | correct |  |
| Lightning Blast | complete | seeded | `f5e1774a2f0dc6ca` | exact | correct |  |
| Zap | complete | seeded | `de960f54ffa89bcd` | exact | correct |  |
| Braingeyser | complete | seeded | `57223d16b701ed8b` | exact | correct | X draw lowered as amountIsX for target player; covered now that the X short-circuit is gone. |
| Lightning Strike | complete | seeded | `bbccde0855d6019c` | exact | correct |  |
| Utter End | complete | seeded | `094a3302c53f6a63` | exact | correct |  |
| Brilliant Plan | complete | seeded | `6421d26553138ace` | exact | correct |  |
| Lightning Bolt | complete | seeded | `1d5f95cae694f03f` | exact | correct |  |
| Gut Shot | complete | seeded | `a8947cf9596502dc` | exact | correct | Phyrexian {R/P} cost makes tier not_supported (scenario_cost_unpayable), the accepted pattern; reminder text skipped. |
| Hornet Sting | complete | seeded | `d71311a3e05ba323` | exact | correct |  |
| Anguished Unmaking | complete | seeded | `dfce5375bdfdcc32` | exact | correct |  |
| Day of Judgment | complete | seeded | `9b57439f2fa534a5` | exact | correct |  |
| Cancel | complete | seeded | `0ebb544b675135b1` | exact | correct |  |
| Impale | complete | seeded | `92f16881fcad7601` | exact | correct |  |
| Neutralize | complete | seeded | `fcbf0f521a667845` | exact | correct | Cycling {2} lowered to a hand-zone discard-self draw ability. |
| Fumigate | complete | seeded | `ba2d2c5065f183dd` | exact | correct |  |
| Chain Reaction | complete | seeded | `7e5eed2f7679fbb4` | exact | correct |  |
| Boon of the Wish-Giver | complete | seeded | `3b92ad567d7bbcf6` | exact | correct | Cycling {1} lowered to a hand-zone discard-self draw ability. |
| Swords to Plowshares | complete | seeded | `4c55459652178f80` | exact | correct |  |
| Volcanic Hammer | complete | seeded | `8cb0454fc5362005` | exact | correct |  |
| Wander Off | complete | seeded | `215846adba58ffa0` | exact | correct |  |
| Three Visits | complete | seeded | `a23bf33c6e3659ef` | exact | correct |  |
| Infernal Grasp | complete | seeded | `f5b217b98790557b` | exact | correct |  |
| Dismiss | complete | seeded | `2d1d4838d6d55930` | exact | correct |  |
| Acrobatic Maneuver | partial | seeded | `d9762fac0a329c26` | exact | correct | Gap: flicker line has no production. |
| Inescapable Blaze | partial | seeded | `79cb43b068147e00` | exact | correct | Gap: 'This spell can't be countered.' has no production. |
| Remand | partial | seeded | `9df8589f9b0f02c1` | exact | correct | Counter line correctly left whole rather than read as a plain counter. |
| Ghostfire | partial | seeded | `7ec04a9c7115ccc4` | exact | correct | Gap: color-defining 'is colorless' line unread. |
| Brainbite | partial | seeded | `732d96c25f0b7f70` | exact | correct |  |
| Moonrager's Slash | partial | seeded | `9585abcdc294ec84` | exact | correct | Gap: conditional cost reduction unread. |
| Foil | partial | seeded | `df68b8b176465e07` | exact | correct | Gap: alternative cost unread. |
| Contentious Plan | partial | seeded | `cdbfc4b635ee593a` | exact | correct | Gap: Proliferate not read, so keyword_facts_mismatch plus unmapped span. |
| Grounded for Life | partial | seeded | `4e8ec861563c63f1` | exact | correct | Gap: conditional cost reduction unread. |
| Reviving Dose | partial | seeded | `951c104f4446f4c6` | exact | correct | Gap: no spell production for a bare 'You gain N life.' line. |
| Treasure Cruise | partial | staple/deck | `dd2ce6ac910b7e57` | exact | correct | Delve read as a keyword but not lowerable. |
| Force of Will | partial | staple/deck | `4c34aa4d0787f60e` | exact | correct | Gap: alternative cost unread. |
| Thrill of Possibility | partial | staple/deck | `a091518e29b11622` | exact | correct | Gap: additional discard cost unread. |
| Ponder | partial | staple/deck | `b9bba8dbe4702767` | exact | correct |  |
| Nature's Lore | complete | staple/deck | `a4e40159c4dd6f09` | exact | correct |  |
| Opt | partial | staple/deck | `7169216feb029284` | exact | correct | Gap: Scry 1 not read, so keyword_facts_mismatch plus unmapped span. |
| Ambition's Cost | complete | staple/deck | `6b2e317daaf43a32` | exact | correct |  |
| Supreme Verdict | partial | staple/deck | `1612ae0c9624e3f0` | exact | correct | Gap: 'This spell can't be countered.' has no production. |
| Village Rites | partial | staple/deck | `268a3bff080b6cef` | exact | correct | Gap: additional sacrifice cost unread. |
| Explore | partial | staple/deck | `0772b9eaabae9ad3` | exact | correct |  |
| Into the Story | partial | staple/deck | `301e76fb4d833266` | exact | correct | Gap: conditional cost reduction unread. |
| Night's Whisper | complete | staple/deck | `21f3328a792e350b` | exact | correct |  |
| Counterspell | complete | staple/deck | `0ebb544b675135b1` | exact | correct |  |
| Sublime Exhalation | partial | staple/deck | `b634f693cb704217` | exact | correct | Undaunted read as a keyword but not lowerable. |
| Deadly Rollick | partial | staple/deck | `b455c604a696f55d` | exact | correct | Gap: commander free-cast alternative cost unread. |

## `characteristic.legendary-permanent`

Task 6.16 drew this sample from the support manifest slice D regenerates after the legend rule (grammar digest `b2955feb`, parser `oracle-parser-2`), with a scratch dump of the compiler over the committed seed whose outcome, tree digest, and records digest agree with the manifest for all 4,373 legendary Commander-legal cards. A user is a card whose compiled rules include `characteristic.legendary-permanent`: 4,175 cards, 31 Complete (all Covered) and 4,144 Partial. The 190 legendary cards with an unsupported layout fail before characteristic rules run and carry neither the rule nor the blocker, as do the 32 Commander-legal transform and flip cards that are legendary only on a back face. The draw is the 25 Complete and 10 other users with the lowest `SeededRank.Compute("characteristic.legendary-permanent", oracle id)`, the other 6 Covered cards (`covered`), and the 100 further staple or milestone-deck users. Three sets go beyond Decision 15: every legendary instant and sorcery the rule must refuse (`near-miss`, all 8), Spock, Logical Choice, the one card of the 32 whose only reason was `supertype:Legendary` that did not become Complete (`only-legendary`), and five cards for shapes the draw missed, legendary lands, a Snow land, an enchantment artifact, and an artifact planeswalker (`shape probe`).

The lane checked each row against the seed's type line and Oracle text: the rule applies exactly to legendary cards with a permanent card type and no Instant or Sorcery, lowers to no records, and no user carries `supertype:Legendary`; each near miss carries the blocker with no capability, and its 205.4d reminder line is dropped as reminder text. For the 31 Complete cards the assembled records were dumped and compared to the whole card: 22 are vanilla creatures with stats only, and the rest add vigilance or reach keyword abilities, `{T}` mana abilities, or enters tapped, with nothing dropped. For the Partial users every printed line is either a node or an `unmapped_span`, `not_lowerable`, `keyword_facts_mismatch`, or other blocker that names the unread text. No row is a misread.

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Sokka, Wolf Cove's Protector | complete | seeded | `52b02a3563dea0ef` | exact | correct | Vigilance as a keyword ability, 3/3 stats; no legend record; Covered. |
| Winter Soldier, Bucky Barnes | complete | seeded | `d04abcf54f4c19f4` | exact | correct | 2/2 stats, enters tapped; no legend record; Covered. |
| Isamaru, Hound of Konda | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 2/2 stats; no legend record; Covered. |
| Sunastian Falconer | complete | seeded | `90c10c7e3c4a0cea` | exact | correct | {T} mana ability for {C}{C}, 4/4 stats; no legend record; Covered. |
| Worf, Chief Tactical Officer | complete | seeded | `52b02a3563dea0ef` | exact | correct | Vigilance as a keyword ability, 2/3 stats; no legend record; Covered. |
| Lady Orca | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 7/4 stats; no legend record; Covered. |
| Tyrox, Saurid Tyrant | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 4/1 stats; no legend record; Covered. |
| Jasmine Boreal | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 4/5 stats; no legend record; Covered. |
| Caelorna, Coral Tyrant | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 0/8 stats; no legend record; Covered. |
| Riven Turnbull | complete | seeded | `40d04a83678238b5` | exact | correct | {T} mana ability for {B}, 5/7 stats; no legend record; Covered. |
| Kasimir the Lone Wolf | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 5/3 stats; no legend record; Covered. |
| Happy Hogan, Dauntless Driver | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 2/1 stats; no legend record; Covered. |
| Kalakscion, Hunger Tyrant | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 7/2 stats; no legend record; Covered. |
| Terrian, World Tyrant | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 9/7 stats; no legend record; Covered. |
| Jerrard of the Closed Fist | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 6/5 stats; no legend record; Covered. |
| The Lady of the Mountain | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 5/5 stats; no legend record; Covered. |
| Tobias Andrion | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 4/4 stats; no legend record; Covered. |
| The Fabulous Frog-Man | complete | seeded | `259328e1086a9ff8` | exact | correct | Reach as a keyword ability, 3/3 stats; no legend record; Covered. |
| Black Widow, Natasha Romanoff | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 2/2 stats; no legend record; Covered. |
| Hawkeye, Clint Barton | complete | seeded | `52b02a3563dea0ef` | exact | correct | Vigilance as a keyword ability, 3/5 stats; no legend record; Covered. |
| Sivitri Scarzam | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 6/4 stats; no legend record; Covered. |
| Sir Shandlar of Eberyn | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 4/7 stats; no legend record; Covered. |
| Timeless Lotus | complete | seeded | `879f126d0351b77e` | exact | correct | {T} mana ability for {W}{U}{B}{R}{G}, enters tapped; no legend record; Covered. |
| Yargle, Glutton of Urborg | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 9/3 stats; no legend record; Covered. |
| Sundial, Dawn Tyrant | complete | seeded | `a988bdc3db75567b` | exact | correct | Vanilla: 3/3 stats; no legend record; Covered. |
| Istvan, Butcher of Eln | partial | seeded | `21d8eeff92a487fa` | exact | correct |  |
| Torsten, Founder of Benalia | partial | seeded | `20fd0647a1b6353f` | exact | correct |  |
| Skyship Weatherlight | partial | seeded | `e6620d73cbc9adcd` | exact | correct |  |
| Deanna Troi, Psychic Counsel | partial | seeded | `fda579ab804c70b7` | exact | correct |  |
| Duggan, Private Detective | partial | seeded | `9baf39dbbab6903d` | exact | correct | Characteristic P/T stays blocked by `cap.computed-amounts`; stats rule correctly absent. |
| Splinter, Aging Champion | partial | seeded | `312e5e06cb94b94f` | exact | correct |  |
| Lithoform Engine | partial | seeded | `12090ede309a7dd9` | exact | correct |  |
| General Chang, Cold Warrior | partial | seeded | `4bac02c0c087ed80` | exact | correct |  |
| Grishnákh, Brash Instigator | partial | seeded | `b29426ad2e019b88` | exact | correct |  |
| Sam Kirk, Xenoanthropologist | partial | seeded | `d80a05d4caf4866b` | exact | correct |  |
| Barktooth Warbeard | complete | covered | `a988bdc3db75567b` | exact | correct | Vanilla: 6/5 stats; no legend record; Covered. |
| Yargle and Multani | complete | covered | `a988bdc3db75567b` | exact | correct | Vanilla: 18/6 stats; no legend record; Covered. |
| Princess Lucrezia | complete | covered | `e39430fa8ca80b29` | exact | correct | {T} mana ability for {U}, 5/4 stats; no legend record; Covered. |
| Jedit Ojanen | complete | covered | `a988bdc3db75567b` | exact | correct | Vanilla: 5/5 stats; no legend record; Covered. |
| Torsten Von Ursus | complete | covered | `a988bdc3db75567b` | exact | correct | Vanilla: 5/5 stats; no legend record; Covered. |
| Yargle, Goliath of Otaria | complete | covered | `a988bdc3db75567b` | exact | correct | Vanilla: 3/9 stats; no legend record; Covered. |
| Sliver Overlord | partial | staple/deck | `d33a3bd35d5357f2` | exact | correct |  |
| Estinien Varlineau | partial | staple/deck | `ec3d7295390cde78` | exact | correct |  |
| Aesi, Tyrant of Gyre Strait | partial | staple/deck | `d421914fdadc497f` | exact | correct |  |
| Caesar, Legion's Emperor | partial | staple/deck | `8a282a183df11843` | exact | correct |  |
| Kardur, Doomscourge | partial | staple/deck | `070372ac0f97bcd5` | exact | correct |  |
| Intet, the Dreamer | partial | staple/deck | `520b4cd71416faf6` | exact | correct |  |
| Pantlaza, Sun-Favored | partial | staple/deck | `afa63c176e9c93ec` | exact | correct |  |
| Bladewing the Risen | partial | staple/deck | `6b281bffc01f58bb` | exact | correct |  |
| Jodah, the Unifier | partial | staple/deck | `4c3172d473138fb4` | exact | correct |  |
| Emet-Selch of the Third Seat | partial | staple/deck | `b71f42b8833ee898` | exact | correct |  |
| Zurgo Stormrender | partial | staple/deck | `c5f9cf6c23e6edbc` | exact | correct |  |
| Miirym, Sentinel Wyrm | partial | staple/deck | `5089cc62220e54c4` | exact | correct |  |
| Kykar, Wind's Fury | partial | staple/deck | `21ad290a73938061` | exact | correct |  |
| Betor, Kin to All | partial | staple/deck | `54a042a67dcf60c0` | exact | correct |  |
| Ryusei, the Falling Star | partial | staple/deck | `f5fd5252f8ced556` | exact | correct |  |
| Tiamat | partial | staple/deck | `8b0e731e6b7a1bdd` | exact | correct |  |
| Y'shtola, Night's Blessed | partial | staple/deck | `64ddca08be2f9a20` | exact | correct |  |
| Tataru Taru | partial | staple/deck | `234be0aa1277d2ea` | exact | correct |  |
| The Great Henge | partial | staple/deck | `7cb5f1b21a7831c7` | exact | correct | `{T}: Add {G}{G}. You gain 2 life.` correctly left unmapped rather than read as a bare mana line. |
| Licia, Sanguine Tribune | partial | staple/deck | `fe693767b729aa87` | exact | correct |  |
| Queen Marchesa | partial | staple/deck | `63791b47beff5bea` | exact | correct |  |
| Edgar Markov | partial | staple/deck | `f85e345db8a91dc6` | exact | correct |  |
| Dromoka, the Eternal | partial | staple/deck | `a1b6dbe01977ba17` | exact | correct |  |
| Silumgar, the Drifting Death | partial | staple/deck | `d39b0b033148b480` | exact | correct |  |
| Omnath, Locus of Rage | partial | staple/deck | `7684eed15a09bd97` | exact | correct |  |
| Teval, the Balanced Scale | partial | staple/deck | `73e01f2d6823eb79` | exact | correct |  |
| Drana, Kalastria Bloodchief | partial | staple/deck | `8bad398035552e67` | exact | correct |  |
| Niv-Mizzet, Parun | partial | staple/deck | `e8b31df3e40e1e28` | exact | correct |  |
| Chulane, Teller of Tales | partial | staple/deck | `fab34e045505aa5e` | exact | correct |  |
| Chatterfang, Squirrel General | partial | staple/deck | `d107e604497a4ef5` | exact | correct |  |
| Niv-Mizzet, Dracogenius | partial | staple/deck | `618dc4fc3e3b9945` | exact | correct |  |
| Muldrotha, the Gravetide | partial | staple/deck | `f9e561fb66da8f69` | exact | correct |  |
| Ulalek, Fused Atrocity | partial | staple/deck | `ce868c74000f5746` | exact | correct |  |
| Elas il-Kor, Sadistic Pilgrim | partial | staple/deck | `280122dd70dd93b3` | exact | correct |  |
| Kenrith, the Returned King | partial | staple/deck | `8172276a4c93e9f4` | exact | correct |  |
| Ziatora, the Incinerator | partial | staple/deck | `9ed6f11ce66dd9b7` | exact | correct |  |
| Ramos, Dragon Engine | partial | staple/deck | `cfeda465863985e0` | exact | correct |  |
| Aurelia, the Warleader | partial | staple/deck | `5dd90cea536c002b` | exact | correct |  |
| Morophon, the Boundless | partial | staple/deck | `a60dae380ddf6474` | exact | correct |  |
| Isshin, Two Heavens as One | partial | staple/deck | `64eb4150e5bad2ec` | exact | correct |  |
| Aragorn, the Uniter | partial | staple/deck | `5de49964a741b7d4` | exact | correct |  |
| Ureni of the Unwritten | partial | staple/deck | `9bd9b2ac3d16b39d` | exact | correct |  |
| Teneb, the Harvester | partial | staple/deck | `708b85e2e3c45866` | exact | correct |  |
| Kutzil, Malamet Exemplar | partial | staple/deck | `6b480255255a09d4` | exact | correct |  |
| Fandaniel, Telophoroi Ascian | partial | staple/deck | `b83d5dce716c3d0c` | exact | correct |  |
| Maelstrom Wanderer | partial | staple/deck | `3ac3053df9dddecd` | exact | correct |  |
| Tatyova, Benthic Druid | partial | staple/deck | `c216d8ea1b0c090b` | exact | correct |  |
| Syr Konrad, the Grim | partial | staple/deck | `6b4bc439bd570ee2` | exact | correct |  |
| Ikra Shidiqi, the Usurper | partial | staple/deck | `4a4c93c3e21afdba` | exact | correct |  |
| Reyhan, Last of the Abzan | partial | staple/deck | `cd137de2ae6acdc6` | exact | correct |  |
| Vorel of the Hull Clade | partial | staple/deck | `9a1a93876e87c456` | exact | correct |  |
| Go-Shintai of Life's Origin | partial | staple/deck | `95e5b4edd4a5ee09` | exact | correct |  |
| G'raha Tia, Scion Reborn | partial | staple/deck | `e80f5fd0f22ed0ac` | exact | correct |  |
| Omnath, Locus of Creation | partial | staple/deck | `1777bf6d77fde653` | exact | correct |  |
| Tamiyo, Field Researcher | partial | staple/deck | `d564b69d6907b659` | exact | correct | Legendary planeswalker: the rule claims the supertype; `card_shape` and `card_type:Planeswalker` stay. |
| The Ur-Dragon | partial | staple/deck | `c4dbed5ab42ef0c1` | exact | correct |  |
| Crosis, the Purger | partial | staple/deck | `d096172d981f1b58` | exact | correct |  |
| Hearthhull, the Worldseed | partial | staple/deck | `a177b05b49b89665` | exact | correct | Legendary Spacecraft: rule applies through Artifact; Station `not_lowerable`. |
| The Gitrog Monster | partial | staple/deck | `43ef3c5be10dcc8e` | exact | correct |  |
| Zacama, Primal Calamity | partial | staple/deck | `db453789eb0a4ff8` | exact | correct |  |
| Alphinaud Leveilleur | partial | staple/deck | `c13d32f72087885c` | exact | correct |  |
| Atraxa, Praetors' Voice | partial | staple/deck | `34343302346f2703` | exact | correct |  |
| Atarka, World Render | partial | staple/deck | `d8d99a567425052e` | exact | correct |  |
| The First Sliver | partial | staple/deck | `5cc5ef28facc17d9` | exact | correct |  |
| O-Kagachi, Vengeful Kami | partial | staple/deck | `116c350ef3930330` | exact | correct |  |
| Kolaghan, the Storm's Fury | partial | staple/deck | `c2409bedeb84e394` | exact | correct |  |
| Ojutai, Soul of Winter | partial | staple/deck | `8d402d6474ead6d8` | exact | correct |  |
| Anowon, the Ruin Sage | partial | staple/deck | `5f8a2ee57aee6a55` | exact | correct |  |
| Scion of the Ur-Dragon | partial | staple/deck | `fe16f28cb8edc016` | exact | correct |  |
| Gishath, Sun's Avatar | partial | staple/deck | `ab0b70018f734f0f` | exact | correct |  |
| Ishai, Ojutai Dragonspeaker | partial | staple/deck | `c29b1a3ca2fd7082` | exact | correct |  |
| Annie Joins Up | partial | staple/deck | `4ac650a744bedca4` | exact | correct |  |
| Animar, Soul of Elements | partial | staple/deck | `25ec29821423eee2` | exact | correct |  |
| Taigam, Ojutai Master | partial | staple/deck | `30c00278dd276e01` | exact | correct |  |
| Urianger Augurelt | partial | staple/deck | `7ed65123ea6ab8ad` | exact | correct |  |
| Sliver Hivelord | partial | staple/deck | `8fe28f36a686ed7a` | exact | correct |  |
| Ardbert, Warrior of Darkness | partial | staple/deck | `5c0728d15a4ce737` | exact | correct |  |
| Papalymo Totolymo | partial | staple/deck | `955af95e37f65b56` | exact | correct |  |
| Yarok, the Desecrated | partial | staple/deck | `43105a3326380446` | exact | correct |  |
| Ghave, Guru of Spores | partial | staple/deck | `e2fcf2bc6a1be8a4` | exact | correct |  |
| Lyse Hext | partial | staple/deck | `fde2ef51be55b988` | exact | correct |  |
| Lotho, Corrupt Shirriff | partial | staple/deck | `1594bdfe013e906f` | exact | correct |  |
| Eye of Nidhogg | partial | staple/deck | `5d39fd8718466069` | exact | correct | Legendary Aura now claimed by the rule (the old Aura exemption is gone); unread static and return trigger remain. |
| Mathas, Fiend Seeker | partial | staple/deck | `63fa054ac6388bff` | exact | correct |  |
| Hraesvelgr of the First Brood | partial | staple/deck | `178cbd2427da7c92` | exact | correct |  |
| Sliver Legion | partial | staple/deck | `4c6c6a0cde607a3d` | exact | correct |  |
| Atraxa, Grand Unifier | partial | staple/deck | `7cbe973dbdf32196` | exact | correct |  |
| Thancred Waters | partial | staple/deck | `5d5198e3734676f3` | exact | correct |  |
| Jetmir, Nexus of Revels | partial | staple/deck | `fe5e9c62604ade92` | exact | correct |  |
| Baylen, the Haymaker | partial | staple/deck | `9d1699ed2eff4e19` | exact | correct |  |
| Hermes, Overseer of Elpis | partial | staple/deck | `01f83759c051069e` | exact | correct |  |
| Alisaie Leveilleur | partial | staple/deck | `6a229d39d43e4d67` | exact | correct |  |
| Veyran, Voice of Duality | partial | staple/deck | `324ef0296b3f97d4` | exact | correct |  |
| Korvold, Fae-Cursed King | partial | staple/deck | `76467708c6b8329f` | exact | correct |  |
| Sisay, Weatherlight Captain | partial | staple/deck | `45b4c3866c59a411` | exact | correct |  |
| Wasitora, Nekoru Queen | partial | staple/deck | `8a1ed5325ab6340d` | exact | correct |  |
| Vivi Ornitier | partial | staple/deck | `02023a98b2bb9bb7` | exact | correct |  |
| Jegantha, the Wellspring | partial | staple/deck | `3080a42ae1885855` | exact | correct | Restricted mana line correctly left unmapped. |
| Kilo, Apogee Mind | partial | staple/deck | `00c18d280e4f1dcb` | exact | correct |  |
| Krile Baldesion | partial | staple/deck | `ec81101d665accb3` | exact | correct |  |
| Ashaya's Enduring Bond | partial | near-miss | `3e9c3fb210140bdd` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Yawgmoth's Vile Offering | partial | near-miss | `3a81781a42a3a30d` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Jaya's Immolating Inferno | partial | near-miss | `ac93a98fb9d42607` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Kamahl's Druidic Vow | partial | near-miss | `fca24e16f9a476dd` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Karn's Temporal Sundering | partial | near-miss | `fbff56f715e10898` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Isildur's Fateful Strike | partial | near-miss | `de8b6d17ac6312b3` | exact | correct | Legendary instant: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Primevals' Glorious Rebirth | partial | near-miss | `4493b069b8aa59a6` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| Urza's Ruinous Blast | partial | near-miss | `f14d39bd8b0a2315` | exact | correct | Legendary sorcery: rule refused; `supertype:Legendary` blocker with no capability, plus `card_shape`. |
| The Aetherspark | partial | shape probe | `f988575be33147ad` | exact | correct | Legendary artifact planeswalker: the rule applies through Artifact; `card_shape`, Equipment, and Planeswalker blockers stay. |
| Mikokoro, Center of the Sea | partial | shape probe | `99aab5996a4a5239` | exact | correct | Legendary land: rule beside `characteristic.land-card`, no `card_type:Land` blocker; draw line unmapped. |
| Spock, Logical Choice | partial | only-legendary | `4c6a364956ecb993` | exact | correct | The 32nd card whose only reason was `supertype:Legendary`: now `lowering_rejected` because `{T}: Draw a card.` is a tap-only activated cost the record schema refuses (known slice B gap), not a legend-rule fault. |
| Dark Depths | partial | shape probe | `a7afc0e608d21986` | exact | correct | Legendary Snow land: Snow still records no reason (slice B note); all three lines unmapped. |
| Teferi's Isle | partial | shape probe | `37dc610dcade751e` | exact | correct | Legendary land whose only blocker is phasing (`not_lowerable` `cap.phasing`); mana and enters tapped read. |
| Bident of Thassa | partial | shape probe | `7e04c94230960949` | exact | correct | Legendary enchantment artifact: rule beside `characteristic.permanent-card`; both lines unmapped. |
