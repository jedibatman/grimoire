## Context

TL;DR: four gaps from `migrate-commander-playtesting` close here. Commanders that die to a state-based action go to the graveyard and their owner chooses whether to return them to the command zone; the AI attacks, blocks, and makes that choice deterministically; sign-out ends the playtest first; and the browser offers the bottom-of-hand choice.

Playtests are ephemeral, in-process, and four-seat: the user in `p1` against three of their own decks played by `OpponentPolicy`. The rules library (`src/backend/Grimoire.GameRules`) is pure; every state carries a canonical hash, and the snapshot bundle digest binds `RulesContract.EngineVersion`. The policy reads only the seat's viewer-scoped context and breaks ties with `SeededRank.Compute(seed, playerId, id)`. The session fingerprint binds the AI policy version.

Today `GameState.StateBasedActions.cs` leaves a commander with lethal damage on the battlefield and emits `state_based_action_deferred` once per check. Combat in the engine is simple and exact for one blocker per attacker: damage is simultaneous, the only combat keywords are flying, reach, vigilance, and defender, and each blocker blocks one attacker.

Scope and ownership: one contributor owns every file this change touches; no other session edits them.

## Goals / Non-Goals

**Goals:**

- Let commanders die and come back, with the owner's choice, for state-based deaths.
- Give the AI simple, explainable, deterministic attack, block, and command-zone decisions that replay exactly.
- Free the playtest slot on sign-out.
- Let the human finish any mulligan.

**Non-Goals:**

- The command-zone choice for destroy, sweep, exile, and counter effects, or for a commander that would go to a hand or library. Those keep `commander_replacement_required`.
- Combat lookahead, multi-blocker combat, holding creatures back to defend, or targeting by threat.
- A server-side link between sign-out and playtest sessions.

## Decisions

### D-1. A state-based death moves the commander and leaves its owner a choice

Rule 903.9a makes the command-zone return a state-based choice after the commander reaches the graveyard, so the engine models exactly that:

- `DestroyLethalCreatures` no longer exempts commanders. A commander with lethal damage or zero toughness goes to its owner's graveyard with the usual `state_based_action_applied` event, and the engine appends a `CommanderZoneChoice` (`ObjectId`, `OwnerId`, `CommanderDesignationId`) to the new `CommanderState.ZoneChoices`, in the order the commanders moved. The `state_based_action_deferred` event and its once-per-check bookkeeping go away; `StateBasedActionsPending` counts commanders like any creature.
- **The chooser.** The next choice is the first entry whose owner comes first in APNAP order (`ApnapOrder()`), then list order. Its owner gets exactly two legal actions; every other seat gets none. `LegalActions` checks this right after setup, before combat declarations and priority.
- **The actions.** Type `choose_commander_zone`, identifiers `choose_commander_zone:<objectId>:command` and `choose_commander_zone:<objectId>:graveyard`, in that order, with engine-bound `Args` `{object_id, destination}` (`command` or `graveyard`) and no caller inputs. Because `object_id` is in `Args`, the playtest action view names the card.
- **Applying.** `ChooseCommanderZone(playerId, args)` refuses with the new code `commander_zone_choice_not_pending` unless `object_id` is the next choice's object, `playerId` its owner, and the object is still in that owner's graveyard; a missing or unknown `destination` is `unexpected_action_args`. `command` moves the object from the graveyard to the command zone with `Damage` 0, `Tapped` and `SummoningSick` false, and `ControllerId` its owner; `graveyard` leaves it. Either way the entry is removed and the event `commander_zone_chosen` records `card_id`, `commander_designation_id`, and `destination`. `ApplyAction` then checks state-based actions as for every action.
- **Waiting.** While any choice is pending, `RulesEngine.Dispatch` refuses every action type other than `choose_commander_zone` with the new code `commander_zone_choice_pending`, so no trusted caller can pass, cast, play a land, activate, draw, or move combat past it. Priority itself does not move: after the last choice the same priority holder acts.
- **Losing and finishing.** `LosePlayer` drops the lost player's entries, since their objects leave the game, and `FinishIfDecided` clears every entry when the game finishes, so a finished game holds no choice; its actions keep answering `game_not_active`.
- **Unchanged.** Commander tax still counts casts from the command zone; commander damage stays keyed by designation, so a returned commander keeps counting toward 21.
- **Versions.** `CommanderState` writes `zoneChoices` into the state hash, so the engine version becomes `rules-engine-2` (the "Target Replay And Kernel Contract Versioning" requirement). The canonical encoding is unchanged, so the hash format stays.
- Why not keep the commander on the battlefield until the owner chooses? That is the pre-2020 replacement rule; today the commander dies, death triggers see it die, and the owner chooses afterwards. The graveyard move also gives the later destroy and sweep work a single place to plug in.
- Why two actions instead of one action with an input? Two plain actions need no new browser choice key and no new AI input derivation; the human sees "Return … to the command zone" and "Leave … in the graveyard".

### D-2. AI: return the commander

`choose_commander_zone` scores 995 when `destination` is `command` (reason `return_commander_to_command_zone`) and 985 when it is `graveyard` (reason `leave_commander_in_graveyard`). A commander in the command zone can be cast again for its tax, which is almost always better.

### D-3. AI: attack with creatures that cannot be blocked badly

The policy reads the `declare_attackers` options (rows of `attacker_id` and `defending_player_id`) and the seat's view: permanents' current power, toughness, damage, keywords, and tapped state, and each player's life.

- **Defender.** One defending player for the whole attack: among the defenders the options name, the one with the lowest life, ties by `Rank(defenderId)`.
- **Attacker.** An attacker with an option against that defender attacks when its power is above 0 and no **punishing blocker** exists. A punishing blocker is an untapped creature that defender controls which could block it (it has flying or reach when the attacker has flying, read from the view's keywords) and that would kill it and survive: blocker power ≥ attacker toughness − attacker damage, and blocker toughness − blocker damage > attacker power.
- **Facts.** Power and toughness are the view's current values, a null counting as 0. A creature is indestructible exactly as the engine decides it: `Characteristics.IsIndestructible` or an `IndestructibleEffect` among its characteristics' effects. An indestructible attacker is never killed by a blocker, and an indestructible blocker always survives.
- **Input.** The chosen rows, in option order. Reason `declare_attacks` when at least one row is chosen, otherwise `decline_attacks`. The score stays 450; while a declaration is open it is the seat's only action.

### D-4. AI: block well, chump only to survive

The policy reads the `declare_blockers` options (rows of `blocker_id` and `attacker_id`), the view's combat attackers aimed at the seat, life, and commander damage.

- **Candidates.** Every block comes from a published row, which already excludes tapped blockers and flying attackers the blocker cannot reach. Each blocker blocks at most once and each attacker takes at most one blocker, as the engine requires.
- **Order.** Attackers by descending power, then `Rank(attackerId)`. A **cheap** blocker sorts by ascending power, then toughness, then `Rank(blockerId)`. The facts are those of D-3.
- **Pass 1, good blocks.** For each attacker, the cheapest unused blocker that kills it and survives.
- **Pass 2, safe blocks.** For each still-unblocked attacker, the cheapest unused blocker that survives.
- **Pass 3, survival.** The seat is **threatened** while the unblocked attackers' total power is at least its life, or some unblocked commander's power plus the commander damage it has already dealt the seat is at least 21. While threatened: order the unblocked attackers by whether their own commander damage would reach 21 (those first), then by descending power, then `Rank(attackerId)`; take the first one that has a published row with an unused blocker, block it with the cheapest such blocker, and re-evaluate. Stop when the seat is no longer threatened or no unblocked attacker has such a row; an attacker no blocker can reach is skipped, not a stop.
- **Input.** The chosen rows in option order. Reason `declare_blocks` or `decline_blocks`; score 450.
- `assign_combat_damage` scores 450 with reason `assign_combat_damage` instead of falling through to `unknown_action_type`.

### D-5. AI policy version and walks

The AI policy version becomes `playtester-ai-policy-v2`, so session fingerprints change. The diagnostics allow-list `PlaytestAiPolicyVersions` in `DiagnosticEvents.Playtesting.cs` names v2 so the version still logs, and the main spec's "Playtest Readiness Inputs And Snapshot Adapter" names it. "Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay" says a score is fixed per action type or per kind of decision within one, which the existing commander-cast split already needed. The walk fixture keeps its 24 walks, and its action limit rises from 120 to 300 (an apply-time revision: at 120 actions no walk reaches combat, so no AI attack, block, or commander death would ever be walked; at 300 the walks together make 36 AI attacks, 3 AI blocks, and 2 AI commander returns, and one pass over all 24 takes about 8 seconds). `walks.json` gets new action counts and final hashes from the regenerated walks. Review compares the old and new traces' reason sets and confirms each walk still replays. Every walk must still reach the required reasons; the walk tests add a fixture-wide check that the 24 walks together reach `declare_attacks`, `declare_blocks`, `assign_combat_damage`, and `return_commander_to_command_zone`, and never `unknown_action_type`.

### D-6. Sign-out ends the playtest first

`src/frontend/src/shared/session.ts` gains `onBeforeSignOut(task: () => Promise<unknown>): () => void`. `signOut()` runs every registered task and waits for all to settle, or two seconds, whichever comes first, before `DELETE /app-api/account/session`; a failed or slow task never blocks sign-out. The playtest page registers a task that advances its generation, removes the handle, clears the view, and awaits `endPlaytestSession(sessionId)` while the cookie and antiforgery token are still valid. The `onUserStateDropped` listener stays for sign-outs it did not start.

- Why the browser and not the server? The playtest session belongs to the user, not the browser session, and Accounts ends only the presented browser's lineage; tying them would add an Accounts contract and a second owner for session lifetime. The page that holds the handle is the one place that knows which session to end.
- **Disposal.** The page calls the disposer `onBeforeSignOut` returns when it unmounts, so a later sign-out from another route runs no playtest task.
- **Accepted consequence.** If the sign-out request then fails, the user stays signed in and the playtest is already over; the page shows setup. Ending a game the user just tried to leave is acceptable.
- **Residual:** signing out in another tab removes this tab's handle but cannot send its `DELETE`; that session still idles out. Recorded as deferred.

### D-7. The browser offers the bottom-of-hand choice

Decision: support it. A human who takes a second mulligan otherwise cannot finish setup.

- **Transport.** `PlaytestChoices` maps `objectIds` to `object_ids`, and the documented `PlaytestChoicesRequestBody` gains `ObjectIds` (a list of strings). `PlaytestChoiceCheck` already treats `object_ids` as a list kind and enforces distinct published options within `min` and `max`, which the engine sets to the owed count.
- **Browser.** `objectIds` is a choice key with control `cards`: a native checkbox group of the published options (the human's own hand, labeled by card name), legend "Cards to put on the bottom". Submitting with a count other than the input's `min` shows and announces "Choose exactly 1 card." or "Choose exactly N cards." and sends nothing. The rejection messages become specific: `invalid_bottom_count` "Choose exactly as many cards as you owe to the bottom." and `duplicate_bottom_cards` "Choose each card only once."
- `actionLabel` gains `choose_commander_zone`: "Return <name> to the command zone" or "Leave <name> in the graveyard".

### D-8. Tests

- **Rules library.** `CommanderZoneChoiceTests` and `StateBasedActionTests`: a lethal commander goes to the graveyard and its owner gets the two actions; returning clears damage and offers the recast with tax; leaving keeps it in the graveyard; other seats have no actions and every other action type, priority and non-priority (`assign_combat_damage`) alike, answers `commander_zone_choice_pending`; a game that finishes in the same check holds no choice; two commanders choose in APNAP order; a lost owner's choice is dropped; a forged object answers `commander_zone_choice_not_pending`. `CombatTests`: lethal commander combat damage leads to the choice, and a walk continues past it. Code-set closure covers both new codes; `PublicSurface.txt`, `FoundationRecordTests`, and `SnapshotContractTests` take the new members and version.
- **Policy.** `OpponentPolicyTests`: attacks the lowest-life opponent with safe attackers only, respects flying and reach, declines with no safe attacker; good, safe, and survival blocks, including commander damage; returns the commander; scores combat damage by name; ties by rank.
- **Session and transport.** `PlaytestHttpCommandTests`: the commander block test now ends in the human's command-zone choice and replays; a second mulligan's `bottom_hand` succeeds with `objectIds` and rejects a wrong count or unpublished card. Walk pins are regenerated. Version pins in adapter, session-store, and diagnostics tests move to v2.
- **Browser.** `presentation.test.ts` for the new control, its error, the bottom-hand rejection messages, and the labels (rewriting the case at line 64 that expects no control); `PlaytestView.test.ts` for the pre-sign-out `DELETE` and the bottom-hand control (rewriting the unsupported case near line 606); a new `src/frontend/src/shared/session.test.ts` that sign-out waits for, and is bounded against, registered tasks, and that a disposed task does not run. In `playtest-journeys.e2e.ts`: the choice-kind journey checks two hand cards and sends `objectIds` instead of asserting a disabled button (and the fixture at `support/playtest.ts:534` publishes the choice); the forged-commands journey bottoms cards through the checkboxes after the second mulligan and still rejects a forged list of the wrong length; and the sign-out journey drops its out-of-band `DELETE`, waits for the page's own `DELETE` before the sign-out request, and checks that the session then answers `404`.

## Risks / Trade-offs

- **Engine version bump.** Every snapshot digest and state hash changes. Nothing persists them; replays recorded under `rules-engine-1` refuse with the snapshot mismatch, as designed.
- **A blocking choice.** A pending choice stops every seat. The AI always answers at once; the human sees only those two actions, so the table cannot stall.
- **Simple AI.** The policy can lose games a careful player would win; it is a sparring partner, not an opponent model.

## Plan Review Evidence

- **Round 2 (same reviewer).** All ten round-1 findings resolved and the two new MODIFIED blocks verified word by word; no material findings. Two minors incorporated: a finishing game clears its pending choices (D-1), and the fingerprint sentence's examples are marked as examples. A test nit added a non-priority gate case (D-8). Plan review closed with no further material feedback.
- **Round 1 (independent general-purpose reviewer, code-grounded).** Two material findings: the main spec's "Playtest Readiness Inputs And Snapshot Adapter" still named AI policy v1, and the survival-block pass could be read two ways. Minor findings: the diagnostics allow-list, the existing tests that assert `bottom_hand` is unsupported and the out-of-band sign-out journey, a gate that covered only priority actions, the indestructible source, the per-type score sentence, singular copy and the bottom-hand rejection messages, the sign-out hook's disposal and failure consequence, and the resource suite. Incorporated: MODIFIED blocks for the readiness-inputs and fingerprint requirements; an exact pass-3 loop drawn only from published rows (D-4, and the ADDED requirement); the allow-list (D-5, task 3.1, Impact); the test rewrites (D-8); the gate moved to `Dispatch` for every other action type (D-1, the ADDED rules requirement); the engine's indestructible facts and null power and toughness as 0 (D-3); singular and specific copy (D-7); disposal and the accepted consequence (D-6); and the resource-suite rerun (task 5.1).

## Verification Evidence

- **`pnpm validate`, 2026-11-25.** The first run passed every gate but one Playwright deck journey (`decks-journeys.e2e.ts:228`, the remove announcement still showing the previous add), which this change does not touch; alone it passed 12 of 12 runs, so it is a load-sensitive flake outside this change. After the round-1 review fixes, a full rerun passed: format, build, frontend checks (Vitest 1,260), the .NET lane (5,521 passed, 3 skipped, 0 failed), Playwright (793 passed, 1 skipped), and the stack lane (script tests, image build, and the clean-volume Compose gate with restarts). After the round-2 leftover (a guard in `start()`), `pnpm run frontend:check` passed again (Vitest 1,260).
- **`pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and strict validation of this change.** All pass.
- **Playtest resource suite (`scripts/perf/playtest/perf.mjs`), 2026-11-25,** on a fresh `grimoire-validate` stack limited to 2 CPUs and 2 GiB: every workload passed with zero errors. Per-repetition p95: readiness 9.0 to 12.6 ms (budget 1,500), start 12.8 to 18.0 ms (2,000), action with AI work 25.3 to 26.9 ms (400), read 3.0 to 3.8 ms (50). Sixteen sessions at 500 log steps added 8.4 MiB (budget 512 MiB). The AI's combat evaluation leaves the action latency in line with the earlier 29.7 ms worst p95.

## Implementation Review Evidence

- **Round 2 (same reviewer).** The three fixes verified, with no regressions; no material findings. One leftover incorporated: `start()` returns before tracking a run when a start is already pending, so it can never displace the tracked start. Accepted as within the spec's "never block sign-out" rule: a start slower than the two-second bound, and the single account sign-out request after the task, can still leave a session to idle out. Implementation review closed with no further material feedback.
- **Round 1 (independent general-purpose reviewer, code-grounded, against D-1 to D-8 and the three delta specs).** No material findings. Five minors. Fixed: a stale resolution comment that still described the commander deferral; a start clicked or in flight during the pre-sign-out task could slip past it (the task now keeps Start disabled, waits for the in-flight start, and the stale start awaits its `DELETE`, with a new Vitest case); and the choice looked in every graveyard rather than the owner's (now the owner's only, as D-1 says). Accepted as recorded limitations: pass 3 can chump-block other attackers while a lethal commander it cannot block is skipped, which is D-4 as written; and a commander returned to the command zone keeps its object id, so a recast in the same turn reuses an id that may still sit in the finished combat's attackers, which nothing reads after declarations. A later control-change or sweep change must keep commanders going to their owner's graveyard and revisit the id reuse.
- **Walk evidence reviewed.** The 120-action regeneration was byte-identical to the checked-in walks before the policy change; after it, the reason counts at 120 actions differed only by the renames (`decline_unmodeled_attacks` to `decline_attacks`, 48; `unknown_action_type` to `assign_combat_damage`, 48). No walk reached combat within 120 actions, so the limit moved to 300 (D-5), where the walks together reach 36 AI attacks, 3 AI blocks, and 2 commander returns, which `PlaytestWalkFixtureTests` pins.
