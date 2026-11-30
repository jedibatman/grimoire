# Reviewed Samples

TL;DR: Task 7.3 drew the samples of design Decision 13 from the uncommitted regeneration of the support manifest, for the four productions and three characteristic rules. An independent review lane, a subagent that did not write the grammar, checked each card's tree, spans, round trip, and lowered records against its Oracle text. It found no misread in 820 sample rows (502 distinct cards, since a card is sampled under each template it uses), so the grammar was not changed and the manifest was committed as drawn. The owner signs these tables off at task 8.2.

## Description

- **Draw.** Every user of a template when there are at most 25; otherwise up to 25 Complete users and up to 10 other users ranked by `SeededRank.Compute(<template id>, oracle id)`; plus every user that is a D5 staple or a milestone-deck card. The `Set` column says which: `seeded` for the ranked draw, `staple/deck` for a staple or milestone-deck card.
- **Tree and round trip.** `Tree Digest` is the first 16 hex digits of the card's tree digest in the committed manifest, which pins the tree the lane reviewed. `Round Trip` is `exact` when rendering the tree reproduces the normalized text, so the card has no `round_trip_mismatch` reason; all 820 cards are `exact`.
- **Verdicts.** `correct` means the tree, the spans, the rendered text, and any lowered records agree with the card. A Partial or Failed card is correct when its blockers are the right ones.
- **Notes the lane raised that are not misreads.** They are coverage gaps for later entries:
  - Keywords outside the keyword table (Skulk, Extort, Partner, Prowess, and others) stay unmapped spans.
  - Self references written as "this Aura", "this Vehicle", or "this Spacecraft" are not self tokens, so about 45 sampled lines stay unmapped.
  - Colored basic lands carry reminder text that normalization removes before matching.
  - The samples exercise few of the blocker codes; unit tests and goldens cover those.

| Template | Users | Complete Users | Seeded Draw | Tracked Cards Added | Reviewed | Misreads |
| --- | --- | --- | --- | --- | --- | --- |
| `keyword.list` | 6,737 | 217 | 35 | 93 | 128 | 0 |
| `keyword.enchant-creature` | 877 | 41 | 35 | 1 | 36 | 0 |
| `static.enchanted-creature-modifier` | 325 | 41 | 35 | 1 | 36 | 0 |
| `triggered.self-enters-draw` | 84 | 27 | 35 | 3 | 38 | 0 |
| `characteristic.creature-stats` | 17,335 | 556 | 35 | 195 | 230 | 0 |
| `characteristic.basic-land-mana` | 12 | 12 | 12 | 0 | 12 | 0 |
| `characteristic.permanent-card` | 22,922 | 597 | 35 | 305 | 340 | 0 |

## `keyword.list`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Stormfront Pegasus | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Rib Cage Spider | complete | seeded | `259328e1086a9ff8` | exact | correct | Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Zephyr Sprite | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Carven Caryatid | complete | seeded | `1a724bdd1f8fed54` | exact | correct | Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Phantom Monster | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Risen Sanctuary | complete | seeded | `c774c3d453345c74` | exact | correct |  |
| Rustwing Falcon | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Alaborn Grenadier | complete | seeded | `c774c3d453345c74` | exact | correct |  |
| Towering Indrik | complete | seeded | `259328e1086a9ff8` | exact | correct | Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Hovermyr | complete | seeded | `45c2ba283210cae6` | exact | correct |  |
| Makindi Griffin | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Windseeker Centaur | complete | seeded | `c774c3d453345c74` | exact | correct |  |
| Willow Faerie | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Serra Angel | complete | seeded | `6210a0a509901f1f` | exact | correct | Two single-keyword lines, two nodes. Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Carnivorous Plant | complete | seeded | `0ed771b738625704` | exact | correct |  |
| Diving Griffin | complete | seeded | `45c2ba283210cae6` | exact | correct |  |
| Dawn Gryff | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Consulate Skygate | complete | seeded | `6e8d6692271464c7` | exact | correct | Capability lists reach before defender (catalog order, not printed order); same set. Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Wild Griffin | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Lumengrid Gargoyle | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Enforcer Griffin | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Ornithopter | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Alabaster Kirin | complete | seeded | `45c2ba283210cae6` | exact | correct |  |
| Archers of Qarsi | complete | seeded | `6e8d6692271464c7` | exact | correct | Capability lists reach before defender (catalog order, not printed order); same set. Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Cloud Manta | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct |  |
| Skywarp Skaab | partial | seeded | `b48490e3f651afc8` | exact | correct |  |
| Gorma, the Gullet | partial | seeded | `73bea0078e9696d3` | exact | correct |  |
| Rancid Rats | partial | seeded | `8c0090ccdde1c388` | exact | correct | Gap: "Skulk" line is a plain keyword line left as unmapped_span (skulk not in the keyword table). Deathtouch node correct. |
| Wildwood Patrol | partial | seeded | `7a0db8e5f8ef1a4b` | exact | correct | Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Honeymoon Hearse | partial | seeded | `16d82d8bcbf2562d` | exact | correct |  |
| Linvala, Shield of Sea Gate | partial | seeded | `50d08df3fa17a761` | exact | correct |  |
| Enthusiastic Mechanaut | partial | seeded | `d411bb8bbf687824` | exact | correct |  |
| G'raha Tia | partial | seeded | `334ebb064d173cbd` | exact | correct |  |
| Glorious Enforcer | partial | seeded | `8adc8229e6a83665` | exact | correct | "gains double strike" in body text not taken. |
| Blorbian Buddy | partial | seeded | `d88fcd32f32edec1` | exact | correct |  |
| Professional Face-Breaker | partial | staple/deck | `498d671294799fce` | exact | correct |  |
| Utvara Hellkite | partial | staple/deck | `ff2eed4525b4d818` | exact | correct |  |
| Mirkwood Bats | partial | staple/deck | `41a5bc98572d0cb0` | exact | correct |  |
| Tithe Drinker | partial | staple/deck | `fdd2d7deeac71ef1` | exact | correct | Gap: "Extort" line is a plain keyword line left as unmapped_span. Lifelink node correct. |
| Scourge of Valkas | partial | staple/deck | `11883b9450938888` | exact | correct |  |
| Observed Stasis | partial | staple/deck | `8661359dcb61db40` | exact | correct |  |
| Aurelia, the Warleader | partial | staple/deck | `5dd90cea536c002b` | exact | correct |  |
| Vulturous Zombie | partial | staple/deck | `9122cecb3c88000e` | exact | correct |  |
| Wasitora, Nekoru Queen | partial | staple/deck | `8a1ed5325ab6340d` | exact | correct |  |
| Reveillark | partial | staple/deck | `69782fdfd85c56f0` | exact | correct | "Evoke {5}{W}" (costed) correctly not taken. |
| Territorial Hellkite | partial | staple/deck | `2e19c0b4bdf186ff` | exact | correct |  |
| Mathas, Fiend Seeker | partial | staple/deck | `63fa054ac6388bff` | exact | correct |  |
| Zacama, Primal Calamity | partial | staple/deck | `db453789eb0a4ff8` | exact | correct |  |
| Enduring Scalelord | partial | staple/deck | `729bda942b4befa4` | exact | correct |  |
| Two-Headed Hellkite | partial | staple/deck | `c68af667d6f0e732` | exact | correct | Two non-lowerable keywords, both capabilities named. |
| Ojutai, Soul of Winter | partial | staple/deck | `8d402d6474ead6d8` | exact | correct |  |
| O-Kagachi, Vengeful Kami | partial | staple/deck | `116c350ef3930330` | exact | correct |  |
| Y'shtola, Night's Blessed | partial | staple/deck | `64ddca08be2f9a20` | exact | correct |  |
| Niv-Mizzet, Parun | partial | staple/deck | `e8b31df3e40e1e28` | exact | correct | Keyword line is second line; span [31,37] correct. |
| Falkenrath Noble | partial | staple/deck | `2d36cb2b68742a9e` | exact | correct |  |
| Baleful Strix | partial | staple/deck | `8a03b8e8d9b2e51a` | exact | correct | Partial only because deathtouch is not lowerable. |
| Crimson Honor Guard | partial | staple/deck | `da6df02605773b7a` | exact | correct |  |
| Ramos, Dragon Engine | partial | staple/deck | `cfeda465863985e0` | exact | correct |  |
| Edgar Markov | partial | staple/deck | `f85e345db8a91dc6` | exact | correct | Mid-card line "First strike, haste" matched whole; Eminence line correctly not taken. |
| Ishai, Ojutai Dragonspeaker | partial | staple/deck | `da33d7d6a688c94f` | exact | correct | Gap: "Partner" line is a plain keyword line left as unmapped_span. |
| Alisaie Leveilleur | partial | staple/deck | `6a229d39d43e4d67` | exact | correct | "Partner with ..." (parameterized) correctly not taken; First strike line matched. |
| Krile Baldesion | partial | staple/deck | `ec81101d665accb3` | exact | correct |  |
| Licia, Sanguine Tribune | partial | staple/deck | `fe693767b729aa87` | exact | correct |  |
| Stromkirk Captain | partial | staple/deck | `8582f5861a0c43e1` | exact | correct | "have first strike" in body text not taken. |
| Ryusei, the Falling Star | partial | staple/deck | `f5fd5252f8ced556` | exact | correct | "without flying" in body text not taken. |
| Tyrant's Familiar | partial | staple/deck | `fa04e8e60d4d7c76` | exact | correct |  |
| Drana, Kalastria Bloodchief | partial | staple/deck | `8bad398035552e67` | exact | correct |  |
| Steel Hellkite | partial | staple/deck | `539a81af80a96f3b` | exact | correct |  |
| Vein Drinker | partial | staple/deck | `ae8256cba65813f2` | exact | correct |  |
| Faeburrow Elder | partial | staple/deck | `a8b0c3728c3bc074` | exact | correct |  |
| Kykar, Wind's Fury | partial | staple/deck | `21ad290a73938061` | exact | correct |  |
| Deathbringer Regent | partial | staple/deck | `e7e052ed3f3b45b8` | exact | correct |  |
| Dromoka, the Eternal | partial | staple/deck | `a1b6dbe01977ba17` | exact | correct |  |
| Kilo, Apogee Mind | partial | staple/deck | `00c18d280e4f1dcb` | exact | correct |  |
| Kalonian Hydra | partial | staple/deck | `5321e85fbe1f2854` | exact | correct | Catalog keyword "Double" is a catalog oddity, not this production. |
| Atraxa, Praetors' Voice | partial | staple/deck | `34343302346f2703` | exact | correct | Four keywords; deathtouch and lifelink named as not lowerable. |
| Skeletal Vampire | partial | staple/deck | `050959d4fb7c3e1e` | exact | correct |  |
| Betor, Kin to All | partial | staple/deck | `54a042a67dcf60c0` | exact | correct |  |
| Broodmate Dragon | partial | staple/deck | `5f7a379628deb6b0` | exact | correct |  |
| Spellbound Dragon | partial | staple/deck | `ae450f70b864ff89` | exact | correct |  |
| The Ur-Dragon | partial | staple/deck | `c4dbed5ab42ef0c1` | exact | correct | Keyword line after Eminence line; span [134,140] correct. |
| Niv-Mizzet, Dracogenius | partial | staple/deck | `618dc4fc3e3b9945` | exact | correct |  |
| Patron of the Vein | partial | staple/deck | `9811809e42b6cc27` | exact | correct |  |
| Sangromancer | partial | staple/deck | `78767711b4546bc8` | exact | correct |  |
| Intet, the Dreamer | partial | staple/deck | `520b4cd71416faf6` | exact | correct |  |
| Yarok, the Desecrated | partial | staple/deck | `43105a3326380446` | exact | correct |  |
| Ureni of the Unwritten | partial | staple/deck | `9bd9b2ac3d16b39d` | exact | correct |  |
| Korvold, Fae-Cursed King | partial | staple/deck | `76467708c6b8329f` | exact | correct |  |
| Scalelord Reckoner | partial | staple/deck | `7f56dea18c72385f` | exact | correct |  |
| Ikra Shidiqi, the Usurper | partial | staple/deck | `ff7ef90b52f31bc9` | exact | correct | Gap: "Partner" line is a plain keyword line left as unmapped_span. |
| Darksteel Ingot | partial | staple/deck | `5209d914a81daef6` | exact | correct | Reminder text left in normalizedText; span stops before it, rendered omits it. |
| Gishath, Sun's Avatar | partial | staple/deck | `ab0b70018f734f0f` | exact | correct |  |
| Elas il-Kor, Sadistic Pilgrim | partial | staple/deck | `280122dd70dd93b3` | exact | correct |  |
| The Gitrog Monster | partial | staple/deck | `43ef3c5be10dcc8e` | exact | correct |  |
| Bloodsworn Steward | partial | staple/deck | `31f81eff35610305` | exact | correct |  |
| Torrential Gearhulk | partial | staple/deck | `5ba3e7faf01d4ab5` | exact | correct |  |
| Butcher of Malakir | partial | staple/deck | `7029651c50a08bd8` | exact | correct |  |
| Faerie Mastermind | partial | staple/deck | `856844e9bba6f6e8` | exact | correct | Two single-keyword lines, two nodes. |
| Atraxa, Grand Unifier | partial | staple/deck | `7cbe973dbdf32196` | exact | correct | Four keywords; deathtouch and lifelink named as not lowerable. |
| Stormcatch Mentor | partial | staple/deck | `66f16e7ea00e80ce` | exact | correct | Gap: "Prowess" line is a plain keyword line left as unmapped_span. Haste node correct. |
| Silumgar, the Drifting Death | partial | staple/deck | `d39b0b033148b480` | exact | correct |  |
| Scion of the Ur-Dragon | partial | staple/deck | `fe16f28cb8edc016` | exact | correct |  |
| Atarka, World Render | partial | staple/deck | `d8d99a567425052e` | exact | correct |  |
| Bladewing the Risen | partial | staple/deck | `6b281bffc01f58bb` | exact | correct |  |
| Teval, the Balanced Scale | partial | staple/deck | `73e01f2d6823eb79` | exact | correct |  |
| Sunscorch Regent | partial | staple/deck | `4304d3aa8eb7bdc8` | exact | correct |  |
| Alphinaud Leveilleur | partial | staple/deck | `c13d32f72087885c` | exact | correct | "Partner with ..." (parameterized) correctly not taken; Vigilance line matched. |
| Birds of Paradise | partial | staple/deck | `7264d841927a1889` | exact | correct |  |
| Teneb, the Harvester | partial | staple/deck | `708b85e2e3c45866` | exact | correct |  |
| Ziatora, the Incinerator | partial | staple/deck | `9ed6f11ce66dd9b7` | exact | correct |  |
| Hullbreaker Horror | partial | staple/deck | `1b12471faace0496` | exact | correct |  |
| Hellkite Charger | partial | staple/deck | `1436305d177020a5` | exact | correct |  |
| Queen Marchesa | partial | staple/deck | `63791b47beff5bea` | exact | correct |  |
| Bloodlord of Vaasgoth | partial | staple/deck | `ba242255f1bd7099` | exact | correct | "Bloodthirst 3" correctly not taken; Flying line matched; "gains bloodthirst 3" not misread. |
| Thancred Waters | partial | staple/deck | `5d5198e3734676f3` | exact | correct |  |
| Kheru Mind-Eater | partial | staple/deck | `f27c8b21ae5552c7` | exact | correct |  |
| Orcish Bowmasters | partial | staple/deck | `0b10446948dcd0ef` | exact | correct |  |
| Thrummingbird | partial | staple/deck | `d9e7b963ab4065b8` | exact | correct |  |
| Chulane, Teller of Tales | partial | staple/deck | `fab34e045505aa5e` | exact | correct |  |
| Boneyard Scourge | partial | staple/deck | `ff9243c1a31796e3` | exact | correct |  |
| Tiamat | partial | staple/deck | `8b0e731e6b7a1bdd` | exact | correct |  |
| Crosis, the Purger | partial | staple/deck | `d096172d981f1b58` | exact | correct |  |
| Bloodline Necromancer | partial | staple/deck | `3e6444c78c74f9f2` | exact | correct |  |
| G'raha Tia, Scion Reborn | partial | staple/deck | `e80f5fd0f22ed0ac` | exact | correct |  |
| Kolaghan, the Storm's Fury | partial | staple/deck | `c2409bedeb84e394` | exact | correct | "Dash {3}{B}{R}" (costed) correctly not taken. |
| Savage Ventmaw | partial | staple/deck | `65af5df01f741359` | exact | correct |  |
| Orator of Ojutai | partial | staple/deck | `9ecc71ab4736c0c9` | exact | correct | Mid-card "Defender, flying" matched whole. |
| Vampire Nighthawk | partial | staple/deck | `08b9fe9d2e904540` | exact | correct | Three single-keyword lines, three nodes. Reminder text left in normalizedText; span stops before it, rendered omits it. |

## `keyword.enchant-creature`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Flight | complete | seeded | `11c9b11786efcb0c` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Eternal Warrior | complete | seeded | `2902dbf6fe99e2e7` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Riot Spikes | complete | seeded | `51f52378ab409292` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. Hybrid-mana reminder line precedes it; span [44,60] is exactly the Enchant creature line. |
| One With the Wind | complete | seeded | `d1ea2cf03f19fd6e` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Defensive Stance | complete | seeded | `57a3c3d3ac0d1cdf` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Debilitating Injury | complete | seeded | `919998f665222c93` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Unholy Strength | complete | seeded | `7b001254944266cd` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Enfeeblement | complete | seeded | `decd2a7e29d190d3` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. Span stops before the reminder text, which the normalizer drops. |
| Spectral Flight | complete | seeded | `d1ea2cf03f19fd6e` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Arcane Flight | complete | seeded | `1d51754cd266cf43` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Dead Weight | complete | seeded | `919998f665222c93` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Mantle of Webs | complete | seeded | `933eda16d7e5d8c7` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Mire's Grasp | complete | seeded | `b5877ed1bae863d3` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Hardened-Scale Armor | complete | seeded | `c4c4ee3ff902350b` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Magefire Wings | complete | seeded | `023d802ef568e7a7` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Web | complete | seeded | `cc505d75f2c79bd1` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. Span stops before the reminder text, which the normalizer drops. |
| Siegecraft | complete | seeded | `28b13b732c4b1345` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Wings of Hope | complete | seeded | `350bd7ed2d4b0f7f` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Twisted Experiment | complete | seeded | `0590e21edcf6c123` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Knight's Pledge | complete | seeded | `49cf867471d23d00` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Marked by Honor | complete | seeded | `3c1aaa928f2ecb2e` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Giant Strength | complete | seeded | `49cf867471d23d00` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Sangrite Backlash | complete | seeded | `7650d3108e20f8eb` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Chant of the Skifsang | complete | seeded | `ded59ae8f25cba79` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Nimbus Wings | complete | seeded | `62c91854bc17ef5a` | exact | correct | Span = whole line; render equal; lowered AttachmentEffect(creature) matches. |
| Scavenged Weaponry | partial | seeded | `85df98099a375053` | exact | correct | Span = whole line; render equal. Enchant line correct. FLAG: "When this Aura enters, draw a card." is left unmapped though it plainly fits triggered.self-enters-draw; the {self} slot accepts only "this" + first permanent type ("enchantment"), not "this Aura". |
| Blue Ward | partial | seeded | `77b238b280c0f8ed` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Fylgja | partial | seeded | `1067a699c6b4f671` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Regeneration | partial | seeded | `17d30cf4aea4110b` | exact | correct | Span = whole line; render equal. Span stops before the reminder text. keyword_facts_mismatch comes from Heal/Regenerate facts, not this production. |
| Armor of Faith | partial | seeded | `16bfbb61bb45549e` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Flickering Ward | partial | seeded | `4d9d4215f93393c3` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Infernal Scarring | partial | seeded | `eab69faee44caf47` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Giant Spectacle | partial | seeded | `05506040facd0458` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Kjeldoran Pride | partial | seeded | `5a2512011b0619b6` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Ichthyomorphosis | partial | seeded | `4e5649ab22ff24f0` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Eye of Nidhogg | partial | staple/deck | `5d39fd8718466069` | exact | correct | Span = whole line; render equal. Enchant line correct; rest unmapped as expected (keyword_facts_mismatch is Goad). |

## `static.enchanted-creature-modifier`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Knight's Pledge | complete | seeded | `49cf867471d23d00` | exact | correct | Span = whole line; render equal; lowered P/T +2/+2 matches. |
| Siegecraft | complete | seeded | `28b13b732c4b1345` | exact | correct | Span = whole line; render equal; lowered P/T +2/+4 matches. |
| Marked by Honor | complete | seeded | `3c1aaa928f2ecb2e` | exact | correct | Span = whole line; render equal; lowered P/T +2/+2, keyword vigilance matches. Span ends before vigilance reminder text. |
| Sensory Deprivation | complete | seeded | `f21ec9bb6dde19fd` | exact | correct | Span = whole line; render equal; lowered P/T -3/+0 matches. |
| Feast of the Unicorn | complete | seeded | `534bdcc607edd68a` | exact | correct | Span = whole line; render equal; lowered P/T +4/+0 matches. |
| Twisted Experiment | complete | seeded | `0590e21edcf6c123` | exact | correct | Span = whole line; render equal; lowered P/T +3/-1 matches. |
| Candlelight Vigil | complete | seeded | `808471ddba451f71` | exact | correct | Span = whole line; render equal; lowered P/T +3/+2, keyword vigilance matches. |
| Immolation | complete | seeded | `f7647647b6d011d6` | exact | correct | Span = whole line; render equal; lowered P/T +2/-2 matches. |
| Dead Weight | complete | seeded | `919998f665222c93` | exact | correct | Span = whole line; render equal; lowered P/T -2/-2 matches. |
| Oakenform | complete | seeded | `c4c4ee3ff902350b` | exact | correct | Span = whole line; render equal; lowered P/T +3/+3 matches. |
| Hardened-Scale Armor | complete | seeded | `c4c4ee3ff902350b` | exact | correct | Span = whole line; render equal; lowered P/T +3/+3 matches. |
| Arcane Flight | complete | seeded | `1d51754cd266cf43` | exact | correct | Span = whole line; render equal; lowered P/T +1/+1, keyword flying matches. |
| Spectral Flight | complete | seeded | `d1ea2cf03f19fd6e` | exact | correct | Span = whole line; render equal; lowered P/T +2/+2, keyword flying matches. |
| Defensive Stance | complete | seeded | `57a3c3d3ac0d1cdf` | exact | correct | Span = whole line; render equal; lowered P/T -1/+1 matches. |
| Web | complete | seeded | `cc505d75f2c79bd1` | exact | correct | Span = whole line; render equal; lowered P/T +0/+2, keyword reach matches. Span ends before reach reminder text. |
| Torment | complete | seeded | `f21ec9bb6dde19fd` | exact | correct | Span = whole line; render equal; lowered P/T -3/+0 matches. |
| Weakness | complete | seeded | `ddd7039969ba4137` | exact | correct | Span = whole line; render equal; lowered P/T -2/-1 matches. |
| Sangrite Backlash | complete | seeded | `7650d3108e20f8eb` | exact | correct | Span = whole line; render equal; lowered P/T +3/-3 matches. |
| Nimbus Wings | complete | seeded | `62c91854bc17ef5a` | exact | correct | Span = whole line; render equal; lowered P/T +1/+2, keyword flying matches. |
| Vigilance | complete | seeded | `5268ad55eca86b7d` | exact | correct | Span = whole line; render equal; lowered keyword vigilance matches. Span ends before reminder text; keyword-only variant. |
| Hero's Resolve | complete | seeded | `873c4ac74b71713a` | exact | correct | Span = whole line; render equal; lowered P/T +1/+5 matches. |
| Pin to the Earth | complete | seeded | `0dbabb25a45147d0` | exact | correct | Span = whole line; render equal; lowered P/T -6/+0 matches. |
| Giant Strength | complete | seeded | `49cf867471d23d00` | exact | correct | Span = whole line; render equal; lowered P/T +2/+2 matches. |
| One With the Wind | complete | seeded | `d1ea2cf03f19fd6e` | exact | correct | Span = whole line; render equal; lowered P/T +2/+2, keyword flying matches. |
| Divine Transformation | complete | seeded | `c4c4ee3ff902350b` | exact | correct | Span = whole line; render equal; lowered P/T +3/+3 matches. |
| Mantle of the Wolf | partial | seeded | `47ffe8afdb8d61dc` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Boon Satyr | partial | seeded | `22cdde2091ade446` | exact | correct | Span = whole line; render equal. Bestow creature with no Enchant line; modifier line read correctly as +4/+2 (Bestow and Flash handled elsewhere). |
| Triclopean Sight | partial | seeded | `ae3c97353d9b0cfa` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Mageta's Boon | partial | seeded | `0ef742570c424410` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Ghostblade Eidolon | partial | seeded | `d427a7d55c3448ee` | exact | correct | Span = whole line; render equal. Bestow creature; +1/+1 and double strike read right; not lowerable (cap.first-and-double-strike) as expected. |
| Drake Umbra | partial | seeded | `0782b038d57afd00` | exact | correct | Span = whole line; render equal. +3/+3 and flying read right; Umbra armor unmapped (not this production). |
| Swampsnare Trap | partial | seeded | `eca5df02141a9ea4` | exact | correct | Span = whole line; render equal. -5/-3 read right after a cost-reduction line. |
| Crown of Suspicion | partial | seeded | `0e33fc6b1e44cbde` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Dark Privilege | partial | seeded | `b7ad9fee7b809851` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| The Brute | partial | seeded | `cf799adc682c984f` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Animate Dead | partial | staple/deck | `e1df66956da2d112` | exact | correct | Span = whole line; render equal. "Enchant creature card in a graveyard" correctly not taken by keyword.enchant-creature; -1/-0 read right. |

## `triggered.self-enters-draw`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Pond Prophet | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Kavu Climber | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Nimble Innovator | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Generous Stray | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Spirited Companion | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Elvish Visionary | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Cloudkin Seer | complete | seeded | `0e3634ba090ac878` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Wall of Omens | complete | seeded | `24baeae22ca4bf47` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Rhox Oracle | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Council of Advisors | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Muse Drake | complete | seeded | `0e3634ba090ac878` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Striped Bears | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Shaman of Spring | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Skyscanner | complete | seeded | `0e3634ba090ac878` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Roving Harper | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Gallant Citizen | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Kindly Customer | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Gryff Vanguard | complete | seeded | `0e3634ba090ac878` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Merchant of Secrets | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Carven Caryatid | complete | seeded | `1a724bdd1f8fed54` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Messenger Falcons | complete | seeded | `0e3634ba090ac878` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Joraga Visionary | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Wall of Blossoms | complete | seeded | `24baeae22ca4bf47` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Jungle Barrier | complete | seeded | `1a724bdd1f8fed54` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Wistful Selkie | complete | seeded | `71ba5329ca973f90` | exact | correct | Span = whole line; render equal; lowered ETB self draw 1 matches. |
| Brawn, Amadeus Cho | partial | seeded | `6a8f71573df7269f` | exact | correct | Span = whole line; render equal. Short legendary name "Brawn" taken as self; count 1. |
| Proft's Eidetic Memory | partial | seeded | `efcb2cbeb8b9d991` | exact | correct | Span = whole line; render equal. Full card name as self; count 1. |
| Bonds of Mortality | partial | seeded | `e6a2e9afbfed1c19` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Confounding Conundrum | partial | seeded | `864b5f791e3af209` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Treacherous Blessing | partial | seeded | `c9ef30566ff0632a` | exact | correct | Span = whole line; render equal. "three cards" (count 3); no lowered record in sample (Partial), matcher maps three to 3. |
| Silvergill Adept | partial | seeded | `ea5a717ebd3c57b1` | exact | correct | Span = whole line; render equal. Additional-cost line left unmapped; draw line exact. |
| Blood Sun | partial | seeded | `8d6fdd525cb485b8` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Weapons Vendor | partial | seeded | `b2eb73e6abaea938` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Alchemist's Vial | partial | seeded | `c2e7cd4bbfe2ad19` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Blur of Heroism | partial | seeded | `26a6b3fc9c1d5179` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Baleful Strix | partial | staple/deck | `8a03b8e8d9b2e51a` | exact | correct | Span = whole line; render equal. Partial only from other lines. |
| Coveted Jewel | partial | staple/deck | `f5f85393e20817f8` | exact | correct | Span = whole line; render equal. "three cards" (count 3); "that player draws three cards" line correctly not taken. |
| Omnath, Locus of Creation | partial | staple/deck | `1777bf6d77fde653` | exact | correct | Span = whole line; render equal. Short legendary name "Omnath" taken as self; count 1. |

## `characteristic.creature-stats`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Moss Monster | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/6 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Tusked Colossodon | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 6/5 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Warship Scout | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Cloudkin Seer | complete | seeded | `0e3634ba090ac878` | exact | correct | P/T 2/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Knight of the Tusk | complete | seeded | `52b02a3563dea0ef` | exact | correct | P/T 3/7 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Hurloon Minotaur | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/3 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Mahamoti Djinn | complete | seeded | `7577bb7ceefd6fd9` | exact | correct | P/T 5/6 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Merfolk of the Pearl Trident | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 1/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Loxodon Line Breaker | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Ferocious Zheng | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 4/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Independent Troops | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Forest Bear | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Savai Sabertooth | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Femeref Scouts | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 1/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Rotted Hystrix | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/6 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Serra Angel | complete | seeded | `6210a0a509901f1f` | exact | correct | P/T 4/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Sky Ruin Drake | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 2/5 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Vampire Noble | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Blanchwood Treefolk | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 4/5 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Roc of Kher Ridges | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 3/3 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Nyxborn Seaguard | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/5 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Diving Griffin | complete | seeded | `45c2ba283210cae6` | exact | correct | P/T 2/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Starlit Angel | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 3/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Vizzerdrix | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 6/6 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Nimble Innovator | complete | seeded | `71ba5329ca973f90` | exact | correct | P/T 2/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Impulsivity | partial | seeded | `01d44517b7860d78` | exact | correct | P/T 7/5 recorded; blockers: none (none expected) |
| Sky-Blessed Samurai | partial | seeded | `5f306a1010483abb` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Ria Ivor, Bane of Bladehold | partial | seeded | `d2819d37de63fac2` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Leatherhead, Swamp Stalker | partial | seeded | `d76fc38eb6700540` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Iridescent Tiger | partial | seeded | `37cd5bbcd138ce25` | exact | correct | P/T 3/4 recorded; blockers: none (none expected) |
| Stalactite Stalker | partial | seeded | `ee8a683663389757` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Zof Shade | partial | seeded | `ba60ed22051ce1e8` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Shieldhide Dragon | partial | seeded | `79446a5ee9be8989` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Somberwald Sage | partial | seeded | `66cd55c0c23f1996` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Garruk's Packleader | partial | seeded | `c7a067cbdb3023c3` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Solemn Simulacrum | partial | staple/deck | `d90405b5987f4e97` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Professional Face-Breaker | partial | staple/deck | `498d671294799fce` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Vivi Ornitier | partial | staple/deck | `02023a98b2bb9bb7` | exact | correct | P/T 0/3 recorded; blockers: supertype:Legendary |
| Utvara Hellkite | partial | staple/deck | `ff2eed4525b4d818` | exact | correct | P/T 6/6 recorded; blockers: none (none expected) |
| Mirkwood Bats | partial | staple/deck | `41a5bc98572d0cb0` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Avacyn's Pilgrim | partial | staple/deck | `bc32d8315e17881a` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Tithe Drinker | partial | staple/deck | `fdd2d7deeac71ef1` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Tatyova, Benthic Druid | partial | staple/deck | `c216d8ea1b0c090b` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Scourge of Valkas | partial | staple/deck | `11883b9450938888` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Anowon, the Ruin Sage | partial | staple/deck | `5f8a2ee57aee6a55` | exact | correct | P/T 4/3 recorded; blockers: supertype:Legendary |
| Bloom Tender | partial | staple/deck | `28986ae16f713ecc` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Aurelia, the Warleader | partial | staple/deck | `5dd90cea536c002b` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Festercreep | partial | staple/deck | `3566fdb97f4027a0` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Zurgo Stormrender | partial | staple/deck | `c5f9cf6c23e6edbc` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Vulturous Zombie | partial | staple/deck | `9122cecb3c88000e` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Lotho, Corrupt Shirriff | partial | staple/deck | `1594bdfe013e906f` | exact | correct | P/T 2/1 recorded; blockers: supertype:Legendary |
| Wasitora, Nekoru Queen | partial | staple/deck | `8a1ed5325ab6340d` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Syr Konrad, the Grim | partial | staple/deck | `6b4bc439bd570ee2` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Omnath, Locus of Rage | partial | staple/deck | `7684eed15a09bd97` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Juniper Order Ranger | partial | staple/deck | `5be9fa6a976ff3eb` | exact | correct | P/T 2/4 recorded; blockers: none (none expected) |
| Reveillark | partial | staple/deck | `69782fdfd85c56f0` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Territorial Hellkite | partial | staple/deck | `2e19c0b4bdf186ff` | exact | correct | P/T 6/5 recorded; blockers: none (none expected) |
| Mathas, Fiend Seeker | partial | staple/deck | `63fa054ac6388bff` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Scavenging Ooze | partial | staple/deck | `c9e9e32f7869e69a` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Elves of Deep Shadow | partial | staple/deck | `c119c8c8ce42154e` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Deathrite Shaman | partial | staple/deck | `31b4d60b8838ae18` | exact | correct | P/T 1/2 recorded; blockers: none (none expected) |
| Zacama, Primal Calamity | partial | staple/deck | `db453789eb0a4ff8` | exact | correct | P/T 9/9 recorded; blockers: supertype:Legendary |
| Enduring Scalelord | partial | staple/deck | `729bda942b4befa4` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Two-Headed Hellkite | partial | staple/deck | `c68af667d6f0e732` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Ojutai, Soul of Winter | partial | staple/deck | `8d402d6474ead6d8` | exact | correct | P/T 5/6 recorded; blockers: supertype:Legendary |
| Estinien Varlineau | partial | staple/deck | `ec3d7295390cde78` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Forgotten Ancient | partial | staple/deck | `d8a253f8486ec1bd` | exact | correct | P/T 0/3 recorded; blockers: none (none expected) |
| Vorel of the Hull Clade | partial | staple/deck | `9a1a93876e87c456` | exact | correct | P/T 1/4 recorded; blockers: supertype:Legendary |
| O-Kagachi, Vengeful Kami | partial | staple/deck | `116c350ef3930330` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Eternal Witness | partial | staple/deck | `5ddc2052d8f21963` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Blood Artist | partial | staple/deck | `11a59e2756e8b62d` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Morbid Opportunist | partial | staple/deck | `84a13b3f5fdd0f53` | exact | correct | P/T 1/3 recorded; blockers: none (none expected) |
| Kutzil, Malamet Exemplar | partial | staple/deck | `6b480255255a09d4` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Y'shtola, Night's Blessed | partial | staple/deck | `64ddca08be2f9a20` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Blood Baron of Vizkopa | partial | staple/deck | `e896b22545d29df9` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Rakish Heir | partial | staple/deck | `8261726a7290de1b` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Papalymo Totolymo | partial | staple/deck | `955af95e37f65b56` | exact | correct | P/T 1/2 recorded; blockers: supertype:Legendary |
| Niv-Mizzet, Parun | partial | staple/deck | `e8b31df3e40e1e28` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Falkenrath Noble | partial | staple/deck | `2d36cb2b68742a9e` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Baleful Strix | partial | staple/deck | `8a03b8e8d9b2e51a` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Gray Merchant of Asphodel | partial | staple/deck | `9b0780b4ac1c2877` | exact | correct | P/T 2/4 recorded; blockers: none (none expected) |
| Fandaniel, Telophoroi Ascian | partial | staple/deck | `b83d5dce716c3d0c` | exact | correct | P/T 4/5 recorded; blockers: supertype:Legendary |
| Crimson Honor Guard | partial | staple/deck | `da6df02605773b7a` | exact | correct | P/T 4/5 recorded; blockers: none (none expected) |
| Reyhan, Last of the Abzan | partial | staple/deck | `db40c254a674cf8b` | exact | correct | P/T 0/0 recorded; blockers: supertype:Legendary |
| Ramos, Dragon Engine | partial | staple/deck | `cfeda465863985e0` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Cruel Celebrant | partial | staple/deck | `8b88fc8d36efecd4` | exact | correct | P/T 1/2 recorded; blockers: none (none expected) |
| Aragorn, the Uniter | partial | staple/deck | `5de49964a741b7d4` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Elvish Mystic | partial | staple/deck | `f64af0c10f6ec4b1` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Edgar Markov | partial | staple/deck | `f85e345db8a91dc6` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Hraesvelgr of the First Brood | partial | staple/deck | `178cbd2427da7c92` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Mayhem Devil | partial | staple/deck | `cc310fe66ab49e13` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Sliver Legion | partial | staple/deck | `4c6c6a0cde607a3d` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Lyse Hext | partial | staple/deck | `4ad3dbfcf0e6453e` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Jodah, the Unifier | partial | staple/deck | `4c3172d473138fb4` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Ishai, Ojutai Dragonspeaker | partial | staple/deck | `da33d7d6a688c94f` | exact | correct | P/T 1/1 recorded; blockers: supertype:Legendary |
| Alisaie Leveilleur | partial | staple/deck | `6a229d39d43e4d67` | exact | correct | P/T 3/2 recorded; blockers: supertype:Legendary |
| Krile Baldesion | partial | staple/deck | `ec81101d665accb3` | exact | correct | P/T 2/1 recorded; blockers: supertype:Legendary |
| The First Sliver | partial | staple/deck | `1a3e49aa12f33f86` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Licia, Sanguine Tribune | partial | staple/deck | `fe693767b729aa87` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Stromkirk Captain | partial | staple/deck | `8582f5861a0c43e1` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Beast Whisperer | partial | staple/deck | `5ddd212264bbec35` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Esper Sentinel | partial | staple/deck | `6023ac268f67011d` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Ryusei, the Falling Star | partial | staple/deck | `f5fd5252f8ced556` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Crystalline Crawler | partial | staple/deck | `eee0a26c17af4cb7` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Tyrant's Familiar | partial | staple/deck | `fa04e8e60d4d7c76` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Emet-Selch of the Third Seat | partial | staple/deck | `b71f42b8833ee898` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Hermes, Overseer of Elpis | partial | staple/deck | `01f83759c051069e` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Isshin, Two Heavens as One | partial | staple/deck | `64eb4150e5bad2ec` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Aesi, Tyrant of Gyre Strait | partial | staple/deck | `d421914fdadc497f` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Drana, Kalastria Bloodchief | partial | staple/deck | `8bad398035552e67` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Llanowar Elves | partial | staple/deck | `f64af0c10f6ec4b1` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Dragonspeaker Shaman | partial | staple/deck | `6ecfe692b21c72da` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Go-Shintai of Life's Origin | partial | staple/deck | `95e5b4edd4a5ee09` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Steel Hellkite | partial | staple/deck | `539a81af80a96f3b` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Vein Drinker | partial | staple/deck | `ae8256cba65813f2` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Faeburrow Elder | partial | staple/deck | `a8b0c3728c3bc074` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Tataru Taru | partial | staple/deck | `234be0aa1277d2ea` | exact | correct | P/T 0/3 recorded; blockers: supertype:Legendary |
| Kykar, Wind's Fury | partial | staple/deck | `21ad290a73938061` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Deathbringer Regent | partial | staple/deck | `e7e052ed3f3b45b8` | exact | correct | P/T 5/6 recorded; blockers: none (none expected) |
| Animar, Soul of Elements | partial | staple/deck | `25ec29821423eee2` | exact | correct | P/T 1/1 recorded; blockers: supertype:Legendary |
| Dromoka, the Eternal | partial | staple/deck | `a1b6dbe01977ba17` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Baylen, the Haymaker | partial | staple/deck | `9d1699ed2eff4e19` | exact | correct | P/T 4/3 recorded; blockers: supertype:Legendary |
| Sliver Overlord | partial | staple/deck | `d33a3bd35d5357f2` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Zulaport Cutthroat | partial | staple/deck | `6ec1340c8b8fc633` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Kilo, Apogee Mind | partial | staple/deck | `00c18d280e4f1dcb` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Kalonian Hydra | partial | staple/deck | `5321e85fbe1f2854` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Urianger Augurelt | partial | staple/deck | `7ed65123ea6ab8ad` | exact | correct | P/T 1/3 recorded; blockers: supertype:Legendary |
| Atraxa, Praetors' Voice | partial | staple/deck | `34343302346f2703` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Skeletal Vampire | partial | staple/deck | `050959d4fb7c3e1e` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Goblin Electromancer | partial | staple/deck | `e333ea86c80da826` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Betor, Kin to All | partial | staple/deck | `54a042a67dcf60c0` | exact | correct | P/T 5/7 recorded; blockers: supertype:Legendary |
| Archmage Emeritus | partial | staple/deck | `b8f84e01a31e7667` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Broodmate Dragon | partial | staple/deck | `5f7a379628deb6b0` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Spellbound Dragon | partial | staple/deck | `ae450f70b864ff89` | exact | correct | P/T 3/5 recorded; blockers: none (none expected) |
| Malakir Bloodwitch | partial | staple/deck | `1d099a0d956ed606` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| The Ur-Dragon | partial | staple/deck | `c4dbed5ab42ef0c1` | exact | correct | P/T 10/10 recorded; blockers: supertype:Legendary |
| Miirym, Sentinel Wyrm | partial | staple/deck | `5089cc62220e54c4` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Niv-Mizzet, Dracogenius | partial | staple/deck | `618dc4fc3e3b9945` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Abzan Falconer | partial | staple/deck | `31e1bf010bc9d666` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Patron of the Vein | partial | staple/deck | `9811809e42b6cc27` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Caesar, Legion's Emperor | partial | staple/deck | `8a282a183df11843` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Sangromancer | partial | staple/deck | `78767711b4546bc8` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Fathom Mage | partial | staple/deck | `02b7dc652f18c282` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Bloodhusk Ritualist | partial | staple/deck | `8edcda6cc48e0c03` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Intet, the Dreamer | partial | staple/deck | `520b4cd71416faf6` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Yarok, the Desecrated | partial | staple/deck | `43105a3326380446` | exact | correct | P/T 3/5 recorded; blockers: supertype:Legendary |
| Dark Impostor | partial | staple/deck | `3dc4a38547ccdefb` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Noble Hierarch | partial | staple/deck | `1689395a6ff1837a` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Ureni of the Unwritten | partial | staple/deck | `9bd9b2ac3d16b39d` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Korvold, Fae-Cursed King | partial | staple/deck | `76467708c6b8329f` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Pawn of Ulamog | partial | staple/deck | `999d6fe7af8a49d3` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Scalelord Reckoner | partial | staple/deck | `7f56dea18c72385f` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Ulalek, Fused Atrocity | partial | staple/deck | `b720c98a2d8127b3` | exact | correct | P/T 2/5 recorded; blockers: supertype:Legendary |
| Storm-Kiln Artist | partial | staple/deck | `8bdc22aee82515db` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Ikra Shidiqi, the Usurper | partial | staple/deck | `ff7ef90b52f31bc9` | exact | correct | P/T 3/7 recorded; blockers: supertype:Legendary |
| Gishath, Sun's Avatar | partial | staple/deck | `ab0b70018f734f0f` | exact | correct | P/T 7/6 recorded; blockers: supertype:Legendary |
| Elas il-Kor, Sadistic Pilgrim | partial | staple/deck | `280122dd70dd93b3` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| The Gitrog Monster | partial | staple/deck | `43ef3c5be10dcc8e` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Bloodsworn Steward | partial | staple/deck | `31f81eff35610305` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Torrential Gearhulk | partial | staple/deck | `5ba3e7faf01d4ab5` | exact | correct | P/T 5/6 recorded; blockers: none (none expected) |
| Pitiless Plunderer | partial | staple/deck | `a6bde8837932657d` | exact | correct | P/T 1/4 recorded; blockers: none (none expected) |
| Butcher of Malakir | partial | staple/deck | `7029651c50a08bd8` | exact | correct | P/T 5/4 recorded; blockers: none (none expected) |
| Ardbert, Warrior of Darkness | partial | staple/deck | `5c0728d15a4ce737` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Faerie Mastermind | partial | staple/deck | `856844e9bba6f6e8` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Tuskguard Captain | partial | staple/deck | `c1be0c505a23b840` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Necroplasm | partial | staple/deck | `7d5c26850cfe0e36` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Scute Swarm | partial | staple/deck | `aec470bd8a092dd0` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Tireless Provisioner | partial | staple/deck | `0ea300bff2deb86b` | exact | correct | P/T 3/2 recorded; blockers: none (none expected) |
| Atraxa, Grand Unifier | partial | staple/deck | `7cbe973dbdf32196` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Captivating Vampire | partial | staple/deck | `accc6ecd6634b2d9` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Maelstrom Wanderer | partial | staple/deck | `6922070d7e396fc3` | exact | correct | P/T 7/5 recorded; blockers: supertype:Legendary |
| Master Biomancer | partial | staple/deck | `d6a2274900507850` | exact | correct | P/T 2/4 recorded; blockers: none (none expected) |
| Stormcatch Mentor | partial | staple/deck | `66f16e7ea00e80ce` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Silumgar, the Drifting Death | partial | staple/deck | `d39b0b033148b480` | exact | correct | P/T 3/7 recorded; blockers: supertype:Legendary |
| Scion of the Ur-Dragon | partial | staple/deck | `fe16f28cb8edc016` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Pantlaza, Sun-Favored | partial | staple/deck | `afa63c176e9c93ec` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Elite Scaleguard | partial | staple/deck | `2768cb1d66ef270c` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Kardur, Doomscourge | partial | staple/deck | `070372ac0f97bcd5` | exact | correct | P/T 4/3 recorded; blockers: supertype:Legendary |
| Morophon, the Boundless | partial | staple/deck | `33fd68d86036a433` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Atarka, World Render | partial | staple/deck | `d8d99a567425052e` | exact | correct | P/T 6/4 recorded; blockers: supertype:Legendary |
| Bladewing the Risen | partial | staple/deck | `6b281bffc01f58bb` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Champion of Lambholt | partial | staple/deck | `57cd79e21b466b4f` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Custodi Soulbinders | partial | staple/deck | `c9c6e7f4e8953a67` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Teval, the Balanced Scale | partial | staple/deck | `73e01f2d6823eb79` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Ignoble Hierarch | partial | staple/deck | `c3c5484b1ce97789` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Sunscorch Regent | partial | staple/deck | `4304d3aa8eb7bdc8` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Bane of the Living | partial | staple/deck | `2134da5f94ab3eea` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Corpsejack Menace | partial | staple/deck | `fe575a05059680ff` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Omnath, Locus of Creation | partial | staple/deck | `1777bf6d77fde653` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Alphinaud Leveilleur | partial | staple/deck | `c13d32f72087885c` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Kenrith, the Returned King | partial | staple/deck | `8172276a4c93e9f4` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Birds of Paradise | partial | staple/deck | `7264d841927a1889` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Teneb, the Harvester | partial | staple/deck | `708b85e2e3c45866` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Ziatora, the Incinerator | partial | staple/deck | `9ed6f11ce66dd9b7` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Hullbreaker Horror | partial | staple/deck | `1b12471faace0496` | exact | correct | P/T 7/8 recorded; blockers: none (none expected) |
| Hellkite Charger | partial | staple/deck | `1436305d177020a5` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Veyran, Voice of Duality | partial | staple/deck | `324ef0296b3f97d4` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Orzhov Advokist | partial | staple/deck | `0da3f3ede4f8063e` | exact | correct | P/T 1/4 recorded; blockers: none (none expected) |
| Queen Marchesa | partial | staple/deck | `63791b47beff5bea` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Bloodlord of Vaasgoth | partial | staple/deck | `ba242255f1bd7099` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Jetmir, Nexus of Revels | partial | staple/deck | `fe5e9c62604ade92` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Thancred Waters | partial | staple/deck | `5d5198e3734676f3` | exact | correct | P/T 3/5 recorded; blockers: supertype:Legendary |
| Deepglow Skate | partial | staple/deck | `8d402aa8f746c24a` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Fyndhorn Elves | partial | staple/deck | `f64af0c10f6ec4b1` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Kheru Mind-Eater | partial | staple/deck | `f27c8b21ae5552c7` | exact | correct | P/T 1/3 recorded; blockers: none (none expected) |
| Sakura-Tribe Elder | partial | staple/deck | `0da5f5e915b21979` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Muldrotha, the Gravetide | partial | staple/deck | `f9e561fb66da8f69` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Taigam, Ojutai Master | partial | staple/deck | `30c00278dd276e01` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Sliver Hivelord | partial | staple/deck | `8fe28f36a686ed7a` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Ghave, Guru of Spores | partial | staple/deck | `e2fcf2bc6a1be8a4` | exact | correct | P/T 0/0 recorded; blockers: supertype:Legendary |
| Goblin Anarchomancer | partial | staple/deck | `aca7adf2e4554df9` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Orcish Bowmasters | partial | staple/deck | `0b10446948dcd0ef` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Thrummingbird | partial | staple/deck | `d9e7b963ab4065b8` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Chulane, Teller of Tales | partial | staple/deck | `fab34e045505aa5e` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Boneyard Scourge | partial | staple/deck | `ff9243c1a31796e3` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Tiamat | partial | staple/deck | `8b0e731e6b7a1bdd` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Jegantha, the Wellspring | partial | staple/deck | `3080a42ae1885855` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Chatterfang, Squirrel General | partial | staple/deck | `fda787b749ac7992` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Crosis, the Purger | partial | staple/deck | `d096172d981f1b58` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Bloodline Necromancer | partial | staple/deck | `3e6444c78c74f9f2` | exact | correct | P/T 3/2 recorded; blockers: none (none expected) |
| G'raha Tia, Scion Reborn | partial | staple/deck | `e80f5fd0f22ed0ac` | exact | correct | P/T 2/3 recorded; blockers: supertype:Legendary |
| Kolaghan, the Storm's Fury | partial | staple/deck | `c2409bedeb84e394` | exact | correct | P/T 4/5 recorded; blockers: supertype:Legendary |
| Savage Ventmaw | partial | staple/deck | `65af5df01f741359` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Viscera Seer | partial | staple/deck | `46c2df6b5b802e68` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Delighted Halfling | partial | staple/deck | `a45fd942b86a38f6` | exact | correct | P/T 1/2 recorded; blockers: none (none expected) |
| Temur Battlecrier | partial | staple/deck | `a8a71fbea0fd3ebb` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Dragonlord's Servant | partial | staple/deck | `7403759419165818` | exact | correct | P/T 1/3 recorded; blockers: none (none expected) |
| Sisay, Weatherlight Captain | partial | staple/deck | `45b4c3866c59a411` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Orator of Ojutai | partial | staple/deck | `9ecc71ab4736c0c9` | exact | correct | P/T 0/4 recorded; blockers: none (none expected) |
| Vampire Nighthawk | partial | staple/deck | `08b9fe9d2e904540` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |

## `characteristic.basic-land-mana`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Wastes | complete | seeded | `35896f0df93f03a5` | exact | correct | tap for {C} matches type line; printed line claimed as no-record node; capability types/cost/ability match |
| Snow-Covered Wastes | complete | seeded | `35896f0df93f03a5` | exact | correct | tap for {C} matches type line; printed line claimed as no-record node; capability types/cost/ability match |
| Swamp | complete | seeded | `be5e37401518f120` | exact | correct | tap for {B} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Snow-Covered Island | complete | seeded | `ef244c2552a3616e` | exact | correct | tap for {U} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Snow-Covered Forest | complete | seeded | `c346fa55ac25a323` | exact | correct | tap for {G} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Mountain | complete | seeded | `746ea01e42f1edd1` | exact | correct | tap for {R} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Snow-Covered Plains | complete | seeded | `9afd5a684ad4ba4c` | exact | correct | tap for {W} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Island | complete | seeded | `ef244c2552a3616e` | exact | correct | tap for {U} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Forest | complete | seeded | `c346fa55ac25a323` | exact | correct | tap for {G} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Plains | complete | seeded | `9afd5a684ad4ba4c` | exact | correct | tap for {W} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Snow-Covered Mountain | complete | seeded | `746ea01e42f1edd1` | exact | correct | tap for {R} matches type line; reminder-only line, no node; capability types/cost/ability match |
| Snow-Covered Swamp | complete | seeded | `be5e37401518f120` | exact | correct | tap for {B} matches type line; reminder-only line, no node; capability types/cost/ability match |

## `characteristic.permanent-card`

| Card | Outcome | Set | Tree Digest | Round Trip | Verdict | Note |
| --- | --- | --- | --- | --- | --- | --- |
| Memnite | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 1/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Kindly Customer | complete | seeded | `71ba5329ca973f90` | exact | correct | P/T 1/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Azure Drake | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 2/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Shatterskull Giant | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 4/3 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Rotting Fensnake | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 5/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Dusk Imp | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 2/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Minotaur Warrior | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/3 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Consulate Skygate | complete | seeded | `6e8d6692271464c7` | exact | correct | P/T 0/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Orazca Frillback | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 4/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Alpine Grizzly | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 4/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Cylian Elf | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Dromoka Warrior | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Makindi Griffin | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 2/4 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Canyon Minotaur | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/3 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Hover Barrier | complete | seeded | `0d62db6e21963569` | exact | correct | P/T 0/6 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Seacoast Drake | complete | seeded | `37e1a68fc6cc5b4b` | exact | correct | P/T 1/3 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Weakness | complete | seeded | `ddd7039969ba4137` | exact | correct | noncreature, no P/T rule; blockers: none (none expected); capability types/cost/effects match facts |
| Chant of the Skifsang | complete | seeded | `ded59ae8f25cba79` | exact | correct | noncreature, no P/T rule; blockers: none (none expected); capability types/cost/effects match facts |
| Coral Eel | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Raptor Companion | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 3/1 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Hulking Devil | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 5/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Sangrite Backlash | complete | seeded | `7650d3108e20f8eb` | exact | correct | noncreature, no P/T rule; blockers: none (none expected); capability types/cost/effects match facts |
| Queen's Bay Soldier | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 2/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Kobolds of Kher Keep | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 0/1 recorded; blockers: none (none expected); capability types/cost/effects match facts; color identity R comes from the card's red color indicator, not invented |
| Prizefighter Construct | complete | seeded | `a988bdc3db75567b` | exact | correct | P/T 6/2 recorded; blockers: none (none expected); capability types/cost/effects match facts |
| Quick Sliver | partial | seeded | `15256da9de4be5c7` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Deadly Insect | partial | seeded | `d77b6d70c535b42d` | exact | correct | P/T 6/1 recorded; blockers: none (none expected) |
| Bloodfire Colossus | partial | seeded | `ed9bff4b4ea14ed7` | exact | correct | P/T 6/6 recorded; blockers: none (none expected) |
| Lotus-Eye Mystics | partial | seeded | `bbfd1fc36409c6a2` | exact | correct | P/T 3/2 recorded; blockers: none (none expected) |
| Drunau Corpse Trawler | partial | seeded | `68b9b56b0cc22a85` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Abbot of Keral Keep | partial | seeded | `ffe29febff85a37d` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Vnwxt, Verbose Host | partial | seeded | `8756b1921ca24ded` | exact | correct | P/T 0/4 recorded; blockers: supertype:Legendary |
| Army Ants | partial | seeded | `214f612a390c2c2b` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Fledgling Djinn | partial | seeded | `e07afa29f9c216fb` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Lashknife Barrier | partial | seeded | `0b6266a5de689d35` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Kindred Discovery | partial | staple/deck | `5bef000fb5ecaec3` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Solemn Simulacrum | partial | staple/deck | `d90405b5987f4e97` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Talisman of Progress | partial | staple/deck | `db6c04fe9c79ec6a` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Doubling Season | partial | staple/deck | `6e979870b2579c9f` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Professional Face-Breaker | partial | staple/deck | `498d671294799fce` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Vivi Ornitier | partial | staple/deck | `02023a98b2bb9bb7` | exact | correct | P/T 0/3 recorded; blockers: supertype:Legendary |
| Utvara Hellkite | partial | staple/deck | `ff2eed4525b4d818` | exact | correct | P/T 6/6 recorded; blockers: none (none expected) |
| Mirkwood Bats | partial | staple/deck | `41a5bc98572d0cb0` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Avacyn's Pilgrim | partial | staple/deck | `bc32d8315e17881a` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Tithe Drinker | partial | staple/deck | `fdd2d7deeac71ef1` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Tatyova, Benthic Druid | partial | staple/deck | `c216d8ea1b0c090b` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Scourge of Valkas | partial | staple/deck | `11883b9450938888` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Commander's Sphere | partial | staple/deck | `a4951831f153568e` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Arcane Signet | partial | staple/deck | `3ea408686140613b` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Anowon, the Ruin Sage | partial | staple/deck | `5f8a2ee57aee6a55` | exact | correct | P/T 4/3 recorded; blockers: supertype:Legendary |
| Bloom Tender | partial | staple/deck | `28986ae16f713ecc` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Crucible of Fire | partial | staple/deck | `7f76c59923c97db7` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Observed Stasis | partial | staple/deck | `8661359dcb61db40` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Dreamstone Hedron | partial | staple/deck | `0d7a42a6e8146f2f` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Aurelia, the Warleader | partial | staple/deck | `5dd90cea536c002b` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Festercreep | partial | staple/deck | `3566fdb97f4027a0` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Zurgo Stormrender | partial | staple/deck | `c5f9cf6c23e6edbc` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Vulturous Zombie | partial | staple/deck | `9122cecb3c88000e` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Lotho, Corrupt Shirriff | partial | staple/deck | `1594bdfe013e906f` | exact | correct | P/T 2/1 recorded; blockers: supertype:Legendary |
| Wasitora, Nekoru Queen | partial | staple/deck | `8a1ed5325ab6340d` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Syr Konrad, the Grim | partial | staple/deck | `6b4bc439bd570ee2` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Talisman of Creativity | partial | staple/deck | `0c15758963fcf9d0` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Smothering Tithe | partial | staple/deck | `1d8bcedaae660366` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Omnath, Locus of Rage | partial | staple/deck | `7684eed15a09bd97` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Juniper Order Ranger | partial | staple/deck | `5be9fa6a976ff3eb` | exact | correct | P/T 2/4 recorded; blockers: none (none expected) |
| Astral Cornucopia | partial | staple/deck | `178d76933ed7e52c` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Reveillark | partial | staple/deck | `69782fdfd85c56f0` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Territorial Hellkite | partial | staple/deck | `2e19c0b4bdf186ff` | exact | correct | P/T 6/5 recorded; blockers: none (none expected) |
| Golgari Signet | partial | staple/deck | `15a45b8196e23daf` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Talisman of Indulgence | partial | staple/deck | `9b22e43bef4aef3a` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Mathas, Fiend Seeker | partial | staple/deck | `63fa054ac6388bff` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Scavenging Ooze | partial | staple/deck | `c9e9e32f7869e69a` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Elves of Deep Shadow | partial | staple/deck | `c119c8c8ce42154e` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Black Market | partial | staple/deck | `e0b38827855e91c6` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Deathrite Shaman | partial | staple/deck | `31b4d60b8838ae18` | exact | correct | P/T 1/2 recorded; blockers: none (none expected) |
| Zacama, Primal Calamity | partial | staple/deck | `db453789eb0a4ff8` | exact | correct | P/T 9/9 recorded; blockers: supertype:Legendary |
| Monastery Siege | partial | staple/deck | `a5993a16bf5725ba` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Enduring Scalelord | partial | staple/deck | `729bda942b4befa4` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Two-Headed Hellkite | partial | staple/deck | `c68af667d6f0e732` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Ojutai, Soul of Winter | partial | staple/deck | `8d402d6474ead6d8` | exact | correct | P/T 5/6 recorded; blockers: supertype:Legendary |
| Estinien Varlineau | partial | staple/deck | `ec3d7295390cde78` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Forgotten Ancient | partial | staple/deck | `d8a253f8486ec1bd` | exact | correct | P/T 0/3 recorded; blockers: none (none expected) |
| Izzet Signet | partial | staple/deck | `d9cb2428ef48bf84` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Vorel of the Hull Clade | partial | staple/deck | `9a1a93876e87c456` | exact | correct | P/T 1/4 recorded; blockers: supertype:Legendary |
| O-Kagachi, Vengeful Kami | partial | staple/deck | `116c350ef3930330` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Eternal Witness | partial | staple/deck | `5ddc2052d8f21963` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Blood Artist | partial | staple/deck | `11a59e2756e8b62d` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Garruk's Uprising | partial | staple/deck | `44229a7c2829dad6` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Wayfarer's Bauble | partial | staple/deck | `a7b3e6f039a6d2b1` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Morbid Opportunist | partial | staple/deck | `84a13b3f5fdd0f53` | exact | correct | P/T 1/3 recorded; blockers: none (none expected) |
| Kutzil, Malamet Exemplar | partial | staple/deck | `6b480255255a09d4` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Y'shtola, Night's Blessed | partial | staple/deck | `64ddca08be2f9a20` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Blood Baron of Vizkopa | partial | staple/deck | `e896b22545d29df9` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Rakish Heir | partial | staple/deck | `8261726a7290de1b` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Papalymo Totolymo | partial | staple/deck | `955af95e37f65b56` | exact | correct | P/T 1/2 recorded; blockers: supertype:Legendary |
| Niv-Mizzet, Parun | partial | staple/deck | `e8b31df3e40e1e28` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Falkenrath Noble | partial | staple/deck | `2d36cb2b68742a9e` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Baleful Strix | partial | staple/deck | `8a03b8e8d9b2e51a` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Gray Merchant of Asphodel | partial | staple/deck | `9b0780b4ac1c2877` | exact | correct | P/T 2/4 recorded; blockers: none (none expected) |
| Fandaniel, Telophoroi Ascian | partial | staple/deck | `b83d5dce716c3d0c` | exact | correct | P/T 4/5 recorded; blockers: supertype:Legendary |
| Armillary Sphere | partial | staple/deck | `ade452ca9bfb6b50` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Underworld Connections | partial | staple/deck | `a8bd8a75a98a1bf6` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Rakdos Signet | partial | staple/deck | `431dc171c518aa34` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Call the Spirit Dragons | partial | staple/deck | `a6465134729f30a2` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Crimson Honor Guard | partial | staple/deck | `da6df02605773b7a` | exact | correct | P/T 4/5 recorded; blockers: none (none expected) |
| Reyhan, Last of the Abzan | partial | staple/deck | `db40c254a674cf8b` | exact | correct | P/T 0/0 recorded; blockers: supertype:Legendary |
| Ramos, Dragon Engine | partial | staple/deck | `cfeda465863985e0` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Cruel Celebrant | partial | staple/deck | `8b88fc8d36efecd4` | exact | correct | P/T 1/2 recorded; blockers: none (none expected) |
| Aragorn, the Uniter | partial | staple/deck | `5de49964a741b7d4` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Elvish Mystic | partial | staple/deck | `f64af0c10f6ec4b1` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Citadel Siege | partial | staple/deck | `e72e4b42952193ba` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Boros Signet | partial | staple/deck | `5b527c84d1887d6d` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Edgar Markov | partial | staple/deck | `f85e345db8a91dc6` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Talisman of Resilience | partial | staple/deck | `e51a31e9730eeea1` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Simic Signet | partial | staple/deck | `e1b400621f448c3c` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Hraesvelgr of the First Brood | partial | staple/deck | `178cbd2427da7c92` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Mayhem Devil | partial | staple/deck | `cc310fe66ab49e13` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Sliver Legion | partial | staple/deck | `4c6c6a0cde607a3d` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Lyse Hext | partial | staple/deck | `4ad3dbfcf0e6453e` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Jodah, the Unifier | partial | staple/deck | `4c3172d473138fb4` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Ishai, Ojutai Dragonspeaker | partial | staple/deck | `da33d7d6a688c94f` | exact | correct | P/T 1/1 recorded; blockers: supertype:Legendary |
| Alisaie Leveilleur | partial | staple/deck | `6a229d39d43e4d67` | exact | correct | P/T 3/2 recorded; blockers: supertype:Legendary |
| Talisman of Dominance | partial | staple/deck | `4b566bf8ae3fca45` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Annie Joins Up | partial | staple/deck | `4ac650a744bedca4` | exact | correct | noncreature, no P/T rule; blockers: supertype:Legendary |
| Frontier Siege | partial | staple/deck | `a5c71a7083ce5934` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Palace Siege | partial | staple/deck | `ce2817243af35579` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Relic of Legends | partial | staple/deck | `d5c27533f59e61ba` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Astrologian's Planisphere | partial | staple/deck | `8c91ac6fc05232ea` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Brave the Sands | partial | staple/deck | `9db030dbf9db1332` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Rhystic Study | partial | staple/deck | `4d9a3169c17f6541` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Krile Baldesion | partial | staple/deck | `ec81101d665accb3` | exact | correct | P/T 2/1 recorded; blockers: supertype:Legendary |
| The First Sliver | partial | staple/deck | `1a3e49aa12f33f86` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Authority of the Consuls | partial | staple/deck | `214b0af600d63019` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Licia, Sanguine Tribune | partial | staple/deck | `fe693767b729aa87` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Champions from Beyond | partial | staple/deck | `8d8f59a1232b658e` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Cauldron of Souls | partial | staple/deck | `e807b039eedb8336` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Stromkirk Captain | partial | staple/deck | `8582f5861a0c43e1` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Duelist's Heritage | partial | staple/deck | `94ba9cb3224aa633` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Blind Obedience | partial | staple/deck | `c6001d612fd7f2a2` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Beast Whisperer | partial | staple/deck | `5ddd212264bbec35` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Esper Sentinel | partial | staple/deck | `6023ac268f67011d` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Ryusei, the Falling Star | partial | staple/deck | `f5fd5252f8ced556` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Crystalline Crawler | partial | staple/deck | `eee0a26c17af4cb7` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| White Auracite | partial | staple/deck | `9169f1aabeb50b2c` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Blue Mage's Cane | partial | staple/deck | `3df801fee9e3d5d8` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Tyrant's Familiar | partial | staple/deck | `fa04e8e60d4d7c76` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Emet-Selch of the Third Seat | partial | staple/deck | `b71f42b8833ee898` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Hermes, Overseer of Elpis | partial | staple/deck | `01f83759c051069e` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Whirlwind of Thought | partial | staple/deck | `f9d55e059271c882` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Isshin, Two Heavens as One | partial | staple/deck | `64eb4150e5bad2ec` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Aesi, Tyrant of Gyre Strait | partial | staple/deck | `d421914fdadc497f` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Skullclamp | partial | staple/deck | `299643c7dc53c2fd` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Drana, Kalastria Bloodchief | partial | staple/deck | `8bad398035552e67` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Moldervine Reclamation | partial | staple/deck | `afbefab6e03e9be5` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Llanowar Elves | partial | staple/deck | `f64af0c10f6ec4b1` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Dragonspeaker Shaman | partial | staple/deck | `6ecfe692b21c72da` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Sol Ring | partial | staple/deck | `784994d5e98e5cef` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Leyline of the Guildpact | partial | staple/deck | `7457344420d13204` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Talisman of Conviction | partial | staple/deck | `38b87571bdfaf732` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Curse of Disturbance | partial | staple/deck | `194512589cfc3d5d` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Curse of Vitality | partial | staple/deck | `3cb3fbbf530bc469` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Go-Shintai of Life's Origin | partial | staple/deck | `95e5b4edd4a5ee09` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Steel Hellkite | partial | staple/deck | `539a81af80a96f3b` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Fist of Suns | partial | staple/deck | `c550f27e7e6c59fd` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Vein Drinker | partial | staple/deck | `ae8256cba65813f2` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Wild Growth | partial | staple/deck | `09cc1c73798ec715` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Faeburrow Elder | partial | staple/deck | `a8b0c3728c3bc074` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Tataru Taru | partial | staple/deck | `234be0aa1277d2ea` | exact | correct | P/T 0/3 recorded; blockers: supertype:Legendary |
| Kykar, Wind's Fury | partial | staple/deck | `21ad290a73938061` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Deathbringer Regent | partial | staple/deck | `e7e052ed3f3b45b8` | exact | correct | P/T 5/6 recorded; blockers: none (none expected) |
| Animar, Soul of Elements | partial | staple/deck | `25ec29821423eee2` | exact | correct | P/T 1/1 recorded; blockers: supertype:Legendary |
| Sanguine Bond | partial | staple/deck | `dadd72542a632674` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Dromoka, the Eternal | partial | staple/deck | `a1b6dbe01977ba17` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Baylen, the Haymaker | partial | staple/deck | `9d1699ed2eff4e19` | exact | correct | P/T 4/3 recorded; blockers: supertype:Legendary |
| Dancer's Chakrams | partial | staple/deck | `21b4fcccebf5893f` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Sliver Overlord | partial | staple/deck | `d33a3bd35d5357f2` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Zulaport Cutthroat | partial | staple/deck | `6ec1340c8b8fc633` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| The Great Henge | partial | staple/deck | `7cb5f1b21a7831c7` | exact | correct | noncreature, no P/T rule; blockers: supertype:Legendary |
| Kilo, Apogee Mind | partial | staple/deck | `00c18d280e4f1dcb` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Kalonian Hydra | partial | staple/deck | `5321e85fbe1f2854` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Heirloom Blade | partial | staple/deck | `8e2a699bda532856` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Urianger Augurelt | partial | staple/deck | `7ed65123ea6ab8ad` | exact | correct | P/T 1/3 recorded; blockers: supertype:Legendary |
| Dimir Signet | partial | staple/deck | `202b94b263a80ffc` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Atraxa, Praetors' Voice | partial | staple/deck | `34343302346f2703` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Skeletal Vampire | partial | staple/deck | `050959d4fb7c3e1e` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Brokers Ascendancy | partial | staple/deck | `fa1f26037640e332` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Goblin Electromancer | partial | staple/deck | `e333ea86c80da826` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Betor, Kin to All | partial | staple/deck | `54a042a67dcf60c0` | exact | correct | P/T 5/7 recorded; blockers: supertype:Legendary |
| Archmage Emeritus | partial | staple/deck | `b8f84e01a31e7667` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Mirari's Wake | partial | staple/deck | `2cde5d25b79482af` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Broodmate Dragon | partial | staple/deck | `5f7a379628deb6b0` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Spellbound Dragon | partial | staple/deck | `ae450f70b864ff89` | exact | correct | P/T 3/5 recorded; blockers: none (none expected) |
| Malakir Bloodwitch | partial | staple/deck | `1d099a0d956ed606` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| The Ur-Dragon | partial | staple/deck | `c4dbed5ab42ef0c1` | exact | correct | P/T 10/10 recorded; blockers: supertype:Legendary |
| Miirym, Sentinel Wyrm | partial | staple/deck | `5089cc62220e54c4` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Blade of the Bloodchief | partial | staple/deck | `715220b3f6ff7f92` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Niv-Mizzet, Dracogenius | partial | staple/deck | `618dc4fc3e3b9945` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Mystic Remora | partial | staple/deck | `1fcc1c53ffcf1d4c` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Abzan Falconer | partial | staple/deck | `31e1bf010bc9d666` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Talisman of Curiosity | partial | staple/deck | `cfe924da4f2aa0d3` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Hearthhull, the Worldseed | partial | staple/deck | `eb2234adfa2c0c4b` | exact | correct | no P/T record; blockers: supertype:Legendary |
| Patron of the Vein | partial | staple/deck | `9811809e42b6cc27` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Caesar, Legion's Emperor | partial | staple/deck | `8a282a183df11843` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Sangromancer | partial | staple/deck | `78767711b4546bc8` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Impact Tremors | partial | staple/deck | `d61678be7f4bd2cc` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Sylvan Library | partial | staple/deck | `af105d7e0191cc75` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Fathom Mage | partial | staple/deck | `02b7dc652f18c282` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Bloodhusk Ritualist | partial | staple/deck | `8edcda6cc48e0c03` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Intet, the Dreamer | partial | staple/deck | `520b4cd71416faf6` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Fellwar Stone | partial | staple/deck | `8de0db1a8097b07e` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Yarok, the Desecrated | partial | staple/deck | `43105a3326380446` | exact | correct | P/T 3/5 recorded; blockers: supertype:Legendary |
| Dark Impostor | partial | staple/deck | `3dc4a38547ccdefb` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Sage's Nouliths | partial | staple/deck | `f108ddc66a15a981` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Coveted Jewel | partial | staple/deck | `f5f85393e20817f8` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Noble Hierarch | partial | staple/deck | `1689395a6ff1837a` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Thought Vessel | partial | staple/deck | `90963cb91a9eea82` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Ureni of the Unwritten | partial | staple/deck | `9bd9b2ac3d16b39d` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Korvold, Fae-Cursed King | partial | staple/deck | `76467708c6b8329f` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Door of Destinies | partial | staple/deck | `810f03e6d3688ced` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Pawn of Ulamog | partial | staple/deck | `999d6fe7af8a49d3` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Scalelord Reckoner | partial | staple/deck | `7f56dea18c72385f` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Mirror of the Forebears | partial | staple/deck | `cc41e6c2be04c2e9` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Ulalek, Fused Atrocity | partial | staple/deck | `b720c98a2d8127b3` | exact | correct | P/T 2/5 recorded; blockers: supertype:Legendary |
| Storm-Kiln Artist | partial | staple/deck | `8bdc22aee82515db` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Ikra Shidiqi, the Usurper | partial | staple/deck | `ff7ef90b52f31bc9` | exact | correct | P/T 3/7 recorded; blockers: supertype:Legendary |
| Hardened Scales | partial | staple/deck | `2cbc1d5507200ea7` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Darksteel Ingot | partial | staple/deck | `5209d914a81daef6` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Gishath, Sun's Avatar | partial | staple/deck | `ab0b70018f734f0f` | exact | correct | P/T 7/6 recorded; blockers: supertype:Legendary |
| Elas il-Kor, Sadistic Pilgrim | partial | staple/deck | `280122dd70dd93b3` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| The Gitrog Monster | partial | staple/deck | `43ef3c5be10dcc8e` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Bloodsworn Steward | partial | staple/deck | `31f81eff35610305` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Torrential Gearhulk | partial | staple/deck | `5ba3e7faf01d4ab5` | exact | correct | P/T 5/6 recorded; blockers: none (none expected) |
| Warleader's Call | partial | staple/deck | `e1fc877c27ea198e` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Pitiless Plunderer | partial | staple/deck | `a6bde8837932657d` | exact | correct | P/T 1/4 recorded; blockers: none (none expected) |
| Butcher of Malakir | partial | staple/deck | `7029651c50a08bd8` | exact | correct | P/T 5/4 recorded; blockers: none (none expected) |
| Ardbert, Warrior of Darkness | partial | staple/deck | `5c0728d15a4ce737` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Faerie Mastermind | partial | staple/deck | `856844e9bba6f6e8` | exact | correct | P/T 2/1 recorded; blockers: none (none expected) |
| Tuskguard Captain | partial | staple/deck | `c1be0c505a23b840` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Necroplasm | partial | staple/deck | `7d5c26850cfe0e36` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Scute Swarm | partial | staple/deck | `aec470bd8a092dd0` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Tireless Provisioner | partial | staple/deck | `0ea300bff2deb86b` | exact | correct | P/T 3/2 recorded; blockers: none (none expected) |
| Atraxa, Grand Unifier | partial | staple/deck | `7cbe973dbdf32196` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Captivating Vampire | partial | staple/deck | `accc6ecd6634b2d9` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Rhythm of the Wild | partial | staple/deck | `67b5596dfbbf2093` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Maelstrom Wanderer | partial | staple/deck | `6922070d7e396fc3` | exact | correct | P/T 7/5 recorded; blockers: supertype:Legendary |
| Master Biomancer | partial | staple/deck | `d6a2274900507850` | exact | correct | P/T 2/4 recorded; blockers: none (none expected) |
| Well of Lost Dreams | partial | staple/deck | `dcc50d6a4cb28509` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Reaper's Scythe | partial | staple/deck | `6188e3cbb6a5ebc3` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Worn Powerstone | partial | staple/deck | `e7de54b9d4496fce` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Maelstrom Nexus | partial | staple/deck | `bb6ed83da731f61a` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Stormcatch Mentor | partial | staple/deck | `66f16e7ea00e80ce` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Silumgar, the Drifting Death | partial | staple/deck | `d39b0b033148b480` | exact | correct | P/T 3/7 recorded; blockers: supertype:Legendary |
| Relic of Sauron | partial | staple/deck | `5eaab8d3746368cf` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Scion of the Ur-Dragon | partial | staple/deck | `fe16f28cb8edc016` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Curse of Bounty | partial | staple/deck | `267927c5dbd34e3b` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Talisman of Hierarchy | partial | staple/deck | `b3135279d46f95ca` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Nihil Spellbomb | partial | staple/deck | `4e1b457e28fee70c` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Pantlaza, Sun-Favored | partial | staple/deck | `afa63c176e9c93ec` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Elite Scaleguard | partial | staple/deck | `2768cb1d66ef270c` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Dragon Tempest | partial | staple/deck | `578e05c54648d0a8` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Curse of Opulence | partial | staple/deck | `8791b49fb80e4526` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Kardur, Doomscourge | partial | staple/deck | `070372ac0f97bcd5` | exact | correct | P/T 4/3 recorded; blockers: supertype:Legendary |
| Morophon, the Boundless | partial | staple/deck | `33fd68d86036a433` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Herald's Horn | partial | staple/deck | `96a727f00a70ff65` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Atarka, World Render | partial | staple/deck | `d8d99a567425052e` | exact | correct | P/T 6/4 recorded; blockers: supertype:Legendary |
| Animate Dead | partial | staple/deck | `e1df66956da2d112` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Bladewing the Risen | partial | staple/deck | `6b281bffc01f58bb` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Eye of Nidhogg | partial | staple/deck | `5d39fd8718466069` | exact | correct | noncreature, no P/T rule; blockers: none (none expected); Legendary Aura exception honored |
| Jeskai Ascendancy | partial | staple/deck | `d45533b1e6b66029` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Champion of Lambholt | partial | staple/deck | `57cd79e21b466b4f` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Curse of Verbosity | partial | staple/deck | `57333d6db82cbc62` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Custodi Soulbinders | partial | staple/deck | `c9c6e7f4e8953a67` | exact | correct | P/T 0/0 recorded; blockers: none (none expected) |
| Bastion of Remembrance | partial | staple/deck | `f531d2c790bc95df` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Swiftfoot Boots | partial | staple/deck | `7e600aa6bb1980bd` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Teval, the Balanced Scale | partial | staple/deck | `73e01f2d6823eb79` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Ignoble Hierarch | partial | staple/deck | `c3c5484b1ce97789` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Sunscorch Regent | partial | staple/deck | `4304d3aa8eb7bdc8` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Mind Stone | partial | staple/deck | `38480f65bf64451e` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Bane of the Living | partial | staple/deck | `2134da5f94ab3eea` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Corpsejack Menace | partial | staple/deck | `fe575a05059680ff` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Lightning Greaves | partial | staple/deck | `2eca7b3e495aa4a3` | exact | correct | noncreature, no P/T rule; blockers: subtype:Equipment |
| Tome of Legends | partial | staple/deck | `c9311e6d43a6959b` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Cathars' Crusade | partial | staple/deck | `625440fc5afe6ce8` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Omnath, Locus of Creation | partial | staple/deck | `1777bf6d77fde653` | exact | correct | P/T 4/4 recorded; blockers: supertype:Legendary |
| Alphinaud Leveilleur | partial | staple/deck | `c13d32f72087885c` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Kenrith, the Returned King | partial | staple/deck | `8172276a4c93e9f4` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Black Market Connections | partial | staple/deck | `d18a04ac8f9b7f9a` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Gruul Signet | partial | staple/deck | `1393fbfc47bf9815` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Birds of Paradise | partial | staple/deck | `7264d841927a1889` | exact | correct | P/T 0/1 recorded; blockers: none (none expected) |
| Teneb, the Harvester | partial | staple/deck | `708b85e2e3c45866` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Ziatora, the Incinerator | partial | staple/deck | `9ed6f11ce66dd9b7` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Hullbreaker Horror | partial | staple/deck | `1b12471faace0496` | exact | correct | P/T 7/8 recorded; blockers: none (none expected) |
| Hellkite Charger | partial | staple/deck | `1436305d177020a5` | exact | correct | P/T 5/5 recorded; blockers: none (none expected) |
| Veyran, Voice of Duality | partial | staple/deck | `324ef0296b3f97d4` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Orzhov Advokist | partial | staple/deck | `0da3f3ede4f8063e` | exact | correct | P/T 1/4 recorded; blockers: none (none expected) |
| Queen Marchesa | partial | staple/deck | `63791b47beff5bea` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Bloodlord of Vaasgoth | partial | staple/deck | `ba242255f1bd7099` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Elemental Bond | partial | staple/deck | `b1fe8c306c9b9cff` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Jetmir, Nexus of Revels | partial | staple/deck | `fe5e9c62604ade92` | exact | correct | P/T 5/4 recorded; blockers: supertype:Legendary |
| Thancred Waters | partial | staple/deck | `5d5198e3734676f3` | exact | correct | P/T 3/5 recorded; blockers: supertype:Legendary |
| Orzhov Signet | partial | staple/deck | `a8ecb970bf0d9995` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Deepglow Skate | partial | staple/deck | `8d402aa8f746c24a` | exact | correct | P/T 3/3 recorded; blockers: none (none expected) |
| Fyndhorn Elves | partial | staple/deck | `f64af0c10f6ec4b1` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Kheru Mind-Eater | partial | staple/deck | `f27c8b21ae5552c7` | exact | correct | P/T 1/3 recorded; blockers: none (none expected) |
| Azorius Signet | partial | staple/deck | `3144b45fee2407b2` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Sakura-Tribe Elder | partial | staple/deck | `0da5f5e915b21979` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Muldrotha, the Gravetide | partial | staple/deck | `f9e561fb66da8f69` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Taigam, Ojutai Master | partial | staple/deck | `30c00278dd276e01` | exact | correct | P/T 3/4 recorded; blockers: supertype:Legendary |
| Sliver Hivelord | partial | staple/deck | `8fe28f36a686ed7a` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Ghave, Guru of Spores | partial | staple/deck | `e2fcf2bc6a1be8a4` | exact | correct | P/T 0/0 recorded; blockers: supertype:Legendary |
| Temur Ascendancy | partial | staple/deck | `79b787a0d73b9c5e` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Ghostly Prison | partial | staple/deck | `16dca06ab6a74308` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Goblin Anarchomancer | partial | staple/deck | `aca7adf2e4554df9` | exact | correct | P/T 2/2 recorded; blockers: none (none expected) |
| Orcish Bowmasters | partial | staple/deck | `0b10446948dcd0ef` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Propaganda | partial | staple/deck | `16dca06ab6a74308` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Thrummingbird | partial | staple/deck | `d9e7b963ab4065b8` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Outpost Siege | partial | staple/deck | `76a5d67c27079840` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Chulane, Teller of Tales | partial | staple/deck | `fab34e045505aa5e` | exact | correct | P/T 2/4 recorded; blockers: supertype:Legendary |
| Phyrexian Arena | partial | staple/deck | `661ff4bd643f760c` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Boneyard Scourge | partial | staple/deck | `ff9243c1a31796e3` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Archaeomancer's Map | partial | staple/deck | `f8a323a6730aa5b2` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Tiamat | partial | staple/deck | `8b0e731e6b7a1bdd` | exact | correct | P/T 7/7 recorded; blockers: supertype:Legendary |
| Kindred Boon | partial | staple/deck | `0934e94626deec0b` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Jegantha, the Wellspring | partial | staple/deck | `3080a42ae1885855` | exact | correct | P/T 5/5 recorded; blockers: supertype:Legendary |
| Chatterfang, Squirrel General | partial | staple/deck | `fda787b749ac7992` | exact | correct | P/T 3/3 recorded; blockers: supertype:Legendary |
| Crosis, the Purger | partial | staple/deck | `d096172d981f1b58` | exact | correct | P/T 6/6 recorded; blockers: supertype:Legendary |
| Bloodline Necromancer | partial | staple/deck | `3e6444c78c74f9f2` | exact | correct | P/T 3/2 recorded; blockers: none (none expected) |
| Talisman of Impulse | partial | staple/deck | `a9e82b0806ac1249` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| G'raha Tia, Scion Reborn | partial | staple/deck | `e80f5fd0f22ed0ac` | exact | correct | P/T 2/3 recorded; blockers: supertype:Legendary |
| Kolaghan, the Storm's Fury | partial | staple/deck | `c2409bedeb84e394` | exact | correct | P/T 4/5 recorded; blockers: supertype:Legendary |
| Savage Ventmaw | partial | staple/deck | `65af5df01f741359` | exact | correct | P/T 4/4 recorded; blockers: none (none expected) |
| Viscera Seer | partial | staple/deck | `46c2df6b5b802e68` | exact | correct | P/T 1/1 recorded; blockers: none (none expected) |
| Delighted Halfling | partial | staple/deck | `a45fd942b86a38f6` | exact | correct | P/T 1/2 recorded; blockers: none (none expected) |
| Temur Battlecrier | partial | staple/deck | `a8a71fbea0fd3ebb` | exact | correct | P/T 4/3 recorded; blockers: none (none expected) |
| Dragonlord's Servant | partial | staple/deck | `7403759419165818` | exact | correct | P/T 1/3 recorded; blockers: none (none expected) |
| Sisay, Weatherlight Captain | partial | staple/deck | `45b4c3866c59a411` | exact | correct | P/T 2/2 recorded; blockers: supertype:Legendary |
| Orator of Ojutai | partial | staple/deck | `9ecc71ab4736c0c9` | exact | correct | P/T 0/4 recorded; blockers: none (none expected) |
| Bred for the Hunt | partial | staple/deck | `6a3e956d0312dbf9` | exact | correct | noncreature, no P/T rule; blockers: none (none expected) |
| Vampire Nighthawk | partial | staple/deck | `08b9fe9d2e904540` | exact | correct | P/T 2/3 recorded; blockers: none (none expected) |
| Timeless Lotus | partial | staple/deck | `294f1905d5a11a87` | exact | correct | noncreature, no P/T rule; blockers: supertype:Legendary |
