## MODIFIED Requirements

### Requirement: Commander Playtester Experience
The Vue application SHALL provide a lazy `playtest` feature at `/decks/:id/playtest`, a sibling route of the deck workspace that requires a session, titled "Playtest", and reached from a workspace link by path and by URL. The URL MUST hold only the deck identifier. The session handle MUST live only in the Session Storage entry `grimoire:playtest`, as JSON with exactly the route's `deckId` and the `sessionId`, so a reload resumes a live session; the selected opponents MUST live only in component memory. A stored handle that answers `404` `playtest-session-not-found` MUST be removed, and the page MUST show setup and announce that the playtest has ended. The entry MUST be removed on a route leave, sign-out, a principal-changed answer, an ended answer, and a stale answer. A non-Commander deck MUST show that the playtester supports Commander decks only and offer no table. Setup MUST offer a keyboard-operable picker of at most three opponent decks and a readiness panel that groups table and deck blockers with their facts, and MUST enable Start only when readiness is ready. The table MUST show the `p1` hand and zones, the opponents' public information, the stack, the phase, and priority; MUST render each legal action's published choices as native radio groups, selects, a number input limited to the published values, or, for the cards to put on the bottom after a mulligan, a native checkbox group that sends exactly the owed count; MUST announce the AI stop reason in a polite live region; MUST offer Continue only after `budget_exhausted`; and MUST show the redacted action log. Every failure branch MUST key on the Problem `type`: an ended session, stale, state conflict (showing the returned view), capacity, not ready, unavailable, a rejected action with the message for its reason, and an unexpected error. A pending command MUST disable the action controls, each command MUST send a fresh `commandId`, and leaving the route MUST end the session. A sign-out started while the page holds a live session MUST first send that session's `DELETE`, waiting at most two seconds; the shell MUST NOT let that wait block the sign-out. The feature MUST add no dependency.

#### Scenario: Open the playtester for a non-Commander deck
- **WHEN** the owner opens `/decks/:id/playtest` for a non-Commander deck
- **THEN** the page states that only Commander decks are supported and offers no opponent picker or table

#### Scenario: Start and act
- **WHEN** the owner selects three opponents, sees a ready report, starts, and takes an action with a target choice
- **THEN** the table renders the `p1` view, the choice offers only published options, and the AI stop reason is announced

#### Scenario: Reload during a game
- **WHEN** the owner reloads the page during a live game
- **THEN** the page resumes the same table, the URL holds no session identifier, and Session Storage holds only the `grimoire:playtest` entry

#### Scenario: Reload after the session ended
- **WHEN** the owner reloads the page after the session expired, was deleted, or was lost to a restart
- **THEN** the page removes the stored handle, shows setup, and announces in the polite live region that the playtest has ended

#### Scenario: Lose the session to a restart
- **WHEN** the web process restarts and the owner then acts
- **THEN** the page removes the stored handle, shows that the playtest has ended, and offers to check readiness and start again

#### Scenario: Play with the keyboard alone
- **WHEN** a keyboard-only user goes from the opponent picker to an action with a target choice
- **THEN** every control is reachable and operable, focus is visible and placed predictably after each step, and announcements use the polite live region

#### Scenario: Bottom cards after a second mulligan
- **WHEN** the owner must put two cards on the bottom and checks two hand cards
- **THEN** the page sends those two published cards as `objectIds`; with another count checked it sends nothing and announces "Choose exactly 2 cards."

#### Scenario: Sign out from the playtest page
- **WHEN** the owner signs out while the page holds a live session
- **THEN** the page sends the session's `DELETE` before the sign-out request and removes the stored handle
