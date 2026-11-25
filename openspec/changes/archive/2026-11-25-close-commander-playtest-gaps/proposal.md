## Why

The Commander playtester shipped on 2026-11-25 (`migrate-commander-playtesting`) with four known gaps that its design (decisions D-36 and D-37) and hand-over notes left as follow-ups:

- **Commanders never die.** The rules library leaves a commander with lethal damage or zero toughness on the battlefield and records a `state_based_action_deferred` event with reason `commander_replacement_required`, because its owner's choice to return it to the command zone is not modeled. Combat between commanders is inert.
- **AI opponents never attack or block.** `OpponentPolicy` always declares no attackers and no blockers, so the human plays against three passive seats.
- **Sign-out leaves the session behind.** Signing out ends the browser session before the playtest page can send its `DELETE`, so the session holds one of the user's three slots and one of the process's sixteen until its 2-hour idle expiry.
- **A second mulligan dead-ends.** The engine publishes the human's own hand as the options of `bottom_hand`'s `object_ids` input, but the browser has no choice key for it and shows the action as unsupported, so a human who takes a second mulligan cannot finish setup.

## What Changes

- **Commander command-zone choice (rules library).** A state-based death (lethal damage or zero toughness) now moves a commander to its owner's graveyard like any creature and leaves its owner a pending choice (rule 903.9a): return it to the command zone, or leave it in the graveyard. While a choice is pending, its owner has exactly two legal actions of the new type `choose_commander_zone` and every other legal action waits. Returning clears its damage, tap, and summoning sickness; commander tax and commander damage carry on as before. The engine version becomes `rules-engine-2`, because the state model gains `CommanderState.ZoneChoices`. Destroy, sweep, exile, and counter effects keep their `commander_replacement_required` deferral.
- **Deterministic AI combat and commander choice.** `OpponentPolicy` declares attacks with every creature no untapped potential blocker could kill while surviving, all at the opponent with the lowest life; blocks attackers it can kill and survive, then attackers it can stop and survive, then chump-blocks only to survive lethal damage or lethal commander damage; always returns its commander to the command zone; and scores `assign_combat_damage` by name. Ties use `SeededRank` as today. The AI policy version becomes `playtester-ai-policy-v2`. The 24 seeded walks are regenerated and reviewed.
- **Sign-out ends the playtest.** The shell's sign-out waits, for at most two seconds, for registered pre-sign-out work; the playtest page registers one that removes its handle and sends its `DELETE` while the browser is still signed in.
- **Bottom-of-hand choice in the browser.** Decision: support it. The browser choice `objectIds` carries the engine's `object_ids` input. The page offers the published hand cards as a native checkbox group and sends exactly the required count; the server checks the list against the published options as it does for attackers and blockers.
- **Tests, docs, and contracts.** Rules-library, policy, session, transport, walk, Vitest, and browser tests; the regenerated application OpenAPI document and browser types; and `README.md` and `docs/architecture.md`.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `mtg-rules-capabilities`: adds "Commander Command-Zone Choice After A State-Based Death", and narrows the commander-replacement boundary of "Explicit Partial Conformance And Unsupported Behavior" to the effects that still defer.
- `commander-playtesting`: adds "Deterministic AI Combat And Commander Choices"; "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI" describes the new AI decisions; "Playtest Readiness Inputs And Snapshot Adapter" names AI policy v2; "Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay" allows a score per kind of decision; "Playtest Browser Transport And Ownership Boundary" adds the bottom-of-hand choice; "Playtest Reload Resume And Stale Handles" ends the session on sign-out.
- `vue-frontend-application`: "Commander Playtester Experience" adds the checkbox choice and the sign-out `DELETE`.

## Impact

- **Rules library:** `src/backend/Grimoire.GameRules/Engine/` (`Bookkeeping.cs`, `GameState.StateBasedActions.cs`, `GameState.Priority.cs`, a new `GameState.CommanderZone.cs`, `RulesEngine.cs`, `RulesEngine.LegalActions.cs`, `RulesErrorCodes.cs`, `RulesContract.cs`) and `tests/Grimoire.GameRules.Tests/` (`PublicSurface.txt`, state-based-action, combat, code-set, and contract tests).
- **Server:** `src/backend/Grimoire.Server/Features/Playtesting/Internal/` (`Game/OpponentPolicy.cs`, `Adapter/PlaytestAdapterContracts.cs`, `Http/PlaytestRequests.cs`, `Http/PlaytestEndpoints.cs`), `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs`, the checked-in `src/backend/Grimoire.Server/openapi/grimoire.json`, and `tests/Grimoire.Server.IntegrationTests/` (policy, walk, HTTP, adapter, session-store, and diagnostics tests) with `tests/Fixtures/playtest/walks/walks.json`.
- **Frontend:** `src/frontend/src/shared/session.ts`, `src/frontend/src/api/playtest.ts` and `generated/`, `src/frontend/src/features/playtest/` (`presentation.ts`, `PlaytestActions.vue`, `PlaytestView.vue`), their Vitest files, a new `src/frontend/src/shared/session.test.ts`, and `src/frontend/e2e/playtest-journeys.e2e.ts` with `support/playtest.ts`.
- **Unchanged:** routes, policies, the database shape, the public `/api/v1` document, session caps and expiry, and every other engine transition.
- **Deferred:** the command-zone choice for destroy, sweep, exile, and counter effects, and for a commander put into a hand or library; a sign-out in another tab still leaves this tab's session to its idle expiry.
