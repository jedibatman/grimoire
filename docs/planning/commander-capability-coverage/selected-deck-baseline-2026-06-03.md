# Selected Deck Coverage Baseline - 2026-06-03

## Scope

This baseline uses the app-runnable coverage export from M1.S1.T4 against the
four local Commander decks selected for the first playtester target.

Command shape:

```bash
rtk mix grimoire.playtest.coverage --user-email <account-email> --human-deck-id 3fb09c0a-1878-4765-8a3f-1508c1203a17 --opponent-deck-id d8395ba7-ba42-43bd-80f9-1fca17ba4f53 --opponent-deck-id 58abe132-7b1e-47ae-b4ac-1bcaf340660a --opponent-deck-id eb3a7aa6-2763-4305-a66c-c77d10de253a
```

The detailed JSON export was written only to a temporary local path and was not
retained in the repository.

## Selected Decks

| Seat | Deck | Deck ID | Unsupported Cards |
| --- | --- | --- | --- |
| Human | Counter Intelligence | `3fb09c0a-1878-4765-8a3f-1508c1203a17` | 89 |
| AI | Quandrix Unlimited | `d8395ba7-ba42-43bd-80f9-1fca17ba4f53` | 85 |
| AI | Silverquill Influence | `58abe132-7b1e-47ae-b4ac-1bcaf340660a` | 82 |
| AI | Witherbloom Pestilence | `eb3a7aa6-2763-4305-a66c-c77d10de253a` | 82 |

## Summary

| Metric | Value |
| --- | ---: |
| Table status | blocked |
| Unsupported card count | 338 |
| Requirement group count | 25 |
| Deck blocker count | 4 |
| Table blocker count | 0 |

Requirement counts below are memberships, not unique cards. A single card may
appear in multiple requirement groups.

## Top Requirement Groups

| Requirement | Category | Count |
| --- | --- | ---: |
| `capability_not_authored` | support_status | 338 |
| `activated_ability` | activated_ability | 157 |
| `triggered_ability` | triggered_ability | 150 |
| `mana_ability` | mana | 113 |
| `nonbasic_mana_source` | mana | 89 |
| `targeting` | targeting | 79 |
| `counter_manipulation` | counter | 77 |
| `replacement_or_prevention` | replacement_effect | 71 |
| `keyword_ability` | keyword | 59 |
| `static_modifier` | continuous_effect | 55 |
| `life_gain_loss` | life_total | 48 |
| `card_draw` | card_flow | 45 |
| `sacrifice` | zone_change | 44 |
| `token_creation` | token | 42 |
| `graveyard_interaction` | graveyard | 34 |
| `attachment` | attachment | 25 |
| `removal_effect` | removal | 25 |
| `shuffle_library` | shuffle | 23 |
| `search_library` | search | 19 |
| `cost_modification` | cost | 13 |

## First Wave Order

1. Capability schema and provider registry.
   This retires the monolithic exact-name bottleneck and gives every later
   mechanic a validation boundary. It must still preserve the unsupported
   blocker until behavior is backed by executable rules.
2. Ability and decision foundation.
   Activated abilities, triggered abilities, targeting, replacement/prevention,
   modes, costs, and pending choices are the broadest blockers and should be
   modeled before card-specific providers.
3. Mana and land behavior.
   Mana abilities and nonbasic mana sources affect a large portion of every
   target deck and are needed before realistic casting, commander tax, and AI
   sequencing can work.
4. Permanent baseline.
   Keywords, static modifiers, counters, proliferate hooks, state-based actions,
   and continuous characteristics unlock much of Counter Intelligence and the
   creature-heavy precons.
5. Card-flow and zone-change effects.
   Draw, sacrifice, token creation, graveyard interaction, removal, search, and
   shuffle provide the first meaningful targeted-spell and board-state actions.
6. Lower-frequency specialty mechanics.
   Attachments, goad, voting/political choice, station, and cost modification
   should follow once the shared primitives above exist.
