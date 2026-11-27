# Staple-Source Validation

TL;DR: the gate ran twice on the same EDHREC sample: first on the 2026-06-01 seed, then on the seed refreshed to Scryfall's 2026-11-27 data. Both runs agree. The raw `edhrec_rank` (V1) fails: 88 of EDHREC's top 100 nonland cards fall inside its top 260 nonland cards, and 16 of EDHREC's top 20 nonbasic lands inside its top 40. The eligibility-adjusted rank (V2) passes every measure: all 100 cards and all 20 lands fall inside its cuts, and its order correlates with EDHREC's at 0.956. The commander diagnostic is low (0.28 on the old seed, 0.33 on the new one), but it does not come from seed age, and V2 still passes when commander popularity is ignored entirely. The owner accepted V2 on 2026-11-27 (task 4.7).

## Sources

| Source | What it gives | Access |
| --- | --- | --- |
| Committed seed `src/catalog-seed/mtg/default_cards_seed.json.gz` | `edhrec_rank`, `game_changer`, color identity, type line, Commander legality | Digests of both seeds in `inputs.json` |
| `https://edhrec.com/top` | Top cards, default window "Past 2 Years", bracket "Any" | Read once, 2026-11-27T15:15:53Z |
| `https://edhrec.com/lands` | Top lands (inclusion order, basics first); no window shown | Read once, 2026-11-27T15:16:04Z |
| `https://edhrec.com/mana-rocks` | Top mana artifacts, default window "Past 2 Years" | Read once, 2026-11-27T15:16:13Z |
| `https://edhrec.com/commanders` | Top commanders, default window "Past 2 Years" | Read once, 2026-11-27T15:16:27Z |

**Page-load log.** An agent read the four pages listed above, each once, in the in-app browser, using page-text extraction only, under the owner's decisions of 2026-11-25 and 2026-11-27. It made no direct endpoint calls, ran no script in the page, and read no network responses. No page showed a challenge or a block, so the owner did not need to finish the sample by hand. Route: agent. The second gate run reused the same sample file; no page was read again.

**Sample file.** `.tmp/analysis/edhrec-sample.txt`. It is ignored by Git and never committed. It has one section per page in the design Decision 5 layout: 100 rows from `/top`, the first 40 rows from `/lands`, 30 from `/mana-rocks`, and 50 from `/commanders`. Its SHA-256 is `3ae074c70ca392dc1d1d73d62c439ccfaf0060320aae1ebed0d4773746be28fb`. Inclusion figures were visible only for the first ten rows of each page. Page-text extraction split four double-faced commanders into one row per face, so the 50 commander rows hold 46 distinct entries. The gate counts each card once.

**What `edhrec_rank` and `game_changer` mean.** This comes from Scryfall's card-object documentation (`https://scryfall.com/docs/api/cards`). During planning, an automated fetch of that page was refused with a 403. On 2026-11-27, at the owner's direction, an agent read the page once in the in-app browser.
- `edhrec_rank` is a nullable integer giving the card's overall rank or popularity on EDHREC, and not every card has one.
- `game_changer` is a nullable boolean, true when the card is on the Commander Game Changer list.
- The documentation gives no time window and no method for the rank.

The rank is best read as EDHREC's overall popularity at the seed's date. Unlike EDHREC's own pages, it is not adjusted for how many decks could play a card.

## Seed Universe

Computed by `tools/staple-coverage.mjs gate` from each seed alone:

| Measure | 2026-06-01 seed | 2026-11-27 seed |
| --- | --- | --- |
| Commander-legal Oracle cards with an `edhrec_rank`, excluding basic lands | 30,901 | 32,575 |
| Nonland / land | 29,833 / 1,068 | 31,434 / 1,141 |
| Commander candidates (legendary creature, or text that says it can be your commander) | 2,928 | 3,670 |
| Oracle cards whose prints disagree on rank | 0 | 0 |
| `game_changer` Oracle cards in the universe | 53 | 53 |

## Variants

- **V1, raw rank.** Ascending `edhrec_rank`.
- **V2, eligibility-adjusted rank.** score = (1 / rank) / s(I), where s(I) is the rank-weighted share of commander candidates whose color identity contains the card's identity I. Partner and background pairs count as single commanders, so identities reachable only through a pair are slightly under-weighted.

Selected identity shares s(I). The full table of 32 is in the gate output and can be reproduced from the seed.

| Identity | 2026-06-01 | 2026-11-27 |
| --- | --- | --- |
| Colorless | 1.000 | 1.000 |
| W | 0.339 | 0.337 |
| U | 0.287 | 0.288 |
| WU | 0.077 | 0.077 |
| UB | 0.079 | 0.076 |
| BG | 0.075 | 0.071 |
| WUBG | 0.018 | 0.017 |
| WUBRG | 0.016 | 0.016 |

## Results

| Measure | Threshold | V1, June | V2, June | V1, November | V2, November |
| --- | --- | --- | --- | --- | --- |
| Nonland recall in top 260 (sample of 100) | ≥ 0.90 | 0.88 | **1.00** | 0.88 | **1.00** |
| Spearman correlation over the nonland sample | ≥ 0.5 | 0.629 | **0.955** | 0.629 | **0.956** |
| Two-way overlap of the top 100 lists | reported | 0.75 | 0.91 | 0.74 | 0.90 |
| Land recall in top 40 nonbasic (sample of 20) | ≥ 0.90 | 0.80 | **1.00** | 0.80 | **1.00** |
| **Pass** | | **no** | **yes** | **no** | **yes** |
| Mana-rock recall in top 260 (diagnostic, sample of 30) | reported | 0.667 | 0.933 | 0.667 | 0.867 |
| Mana-rock Spearman correlation (diagnostic) | reported | 0.556 | 0.989 | 0.557 | 0.986 |

Two runs of `gate` on the refreshed seed produced byte-identical output.

**Commander diagnostic.** All 46 distinct sampled commanders are ranked in both seeds. The Spearman correlation between EDHREC's commander order and their seed ranks is **0.281** on the June seed and **0.334** on the November seed, both below 0.5. Under design Decision 5, this means V2's commander weights are unreliable, and because V2 is the variant that passes, the owner decides whether to accept it.

The low value does not come from the seed's age. Only four of the 46 entries were first printed after 2025-09-01, and leaving them out leaves the June value unchanged (0.282 over 42 entries). The likelier cause is what the rank measures: how many decks a card appears in overall. A commander mostly appears in its own deck, so its rank says little about how often it leads one. None of the 46 has a seed rank under 500.

The weights matter little to V2. As a sensitivity check on the June seed, V2 was rerun with every commander candidate weighted equally, using no rank at all. It still passed every measure: nonland recall 1.00, Spearman 0.963, land recall 1.00. That check used a scratch copy of the script; the committed `gate` mode is unchanged.

## Examples

V1's nonland misses, the same 12 cards on both seeds. Each row gives the EDHREC position, then the card's position in V1's nonland order:

| EDHREC | Card | V1, June | V1, November |
| --- | --- | --- | --- |
| 25 | Ignoble Hierarch | 322 | 336 |
| 55 | Ruinous Ultimatum | 409 | 430 |
| 61 | Noble Hierarch | 529 | 519 |
| 73 | Temur Ascendancy | 600 | 628 |
| 76 | Void Rend | 506 | 502 |
| 83 | Leyline of the Guildpact | 1,297 | 1,329 |
| 89 | Annie Joins Up | 735 | 705 |
| 93 | Faeburrow Elder | 317 | 296 |
| 94 | Avacyn's Pilgrim | 315 | 304 |
| 95 | Morophon, the Boundless | 1,114 | 1,222 |
| 97 | Talisman of Resilience | 290 | 315 |
| 99 | Talisman of Curiosity | 276 | 300 |

Every miss is a card limited to two or more colors, the same color-restriction bias the preliminary look suggested. V2 has no misses on either seed.

The only sample names that matched no card in either universe are the five basic lands, which are excluded by design.

## Provenance Of The Cutoffs

The variants, the 260-card and 40-card cuts, and the thresholds were set during planning, after a 40-card preliminary look at EDHREC's top-cards page and before this sample was collected. They were not changed after the sample was taken. After the first run, the gate code was corrected to resolve every face name, count each card once, count unmatched nonbasic lands as misses, and compute the second overlap direction from the sample's own cards. None of those corrections changed a June measure.

## Decision

**First run.** On 2026-11-27, in chat, the owner was shown every June measure and chose to refresh the seed first. The explanation given then for the commander diagnostic was wrong: it said some top commanders were printed after the seed's date. Lane R2 found that the four unmatched names were back faces. The owner was then given the corrected explanation above. The refresh had already landed (the `refresh-catalog-seed` change), and the owner approved merging it into this branch and rerunning the gate (task 4.7).

**Rerun.** The refreshed seed gives the same result: V1 fails and V2 passes. On 2026-11-27, in chat, the owner acknowledged every measure and accepted V2 for the staple ranking. `analysis/inputs.json` records `V2` as the accepted variant, and the ranking uses the 2026-11-27 seed.
