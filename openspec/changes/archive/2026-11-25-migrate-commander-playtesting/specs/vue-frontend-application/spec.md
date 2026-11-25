## ADDED Requirements

### Requirement: Commander Playtester Experience
The Vue application SHALL provide a lazy `playtest` feature at `/decks/:id/playtest`, a sibling route of the deck workspace that requires a session, titled "Playtest", and reached from a workspace link by path and by URL. The URL MUST hold only the deck identifier. The session handle MUST live only in the Session Storage entry `grimoire:playtest`, as JSON with exactly the route's `deckId` and the `sessionId`, so a reload resumes a live session; the selected opponents MUST live only in component memory. A stored handle that answers `404` `playtest-session-not-found` MUST be removed, and the page MUST show setup and announce that the playtest has ended. The entry MUST be removed on a route leave, sign-out, a principal-changed answer, an ended answer, and a stale answer. A non-Commander deck MUST show that the playtester supports Commander decks only and offer no table. Setup MUST offer a keyboard-operable picker of at most three opponent decks and a readiness panel that groups table and deck blockers with their facts, and MUST enable Start only when readiness is ready. The table MUST show the `p1` hand and zones, the opponents' public information, the stack, the phase, and priority; MUST render each legal action's published choices as native radio groups, selects, or a number input limited to the published values; MUST announce the AI stop reason in a polite live region; MUST offer Continue only after `budget_exhausted`; and MUST show the redacted action log. Every failure branch MUST key on the Problem `type`: an ended session, stale, state conflict (showing the returned view), capacity, not ready, unavailable, a rejected action with the message for its reason, and an unexpected error. A pending command MUST disable the action controls, each command MUST send a fresh `commandId`, and leaving the route MUST end the session. The feature MUST add no dependency.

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

## MODIFIED Requirements

### Requirement: Bounded Frontend Payload And Browser Storage
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, the lazy `admin` route group at or below 60 KiB gzip, the lazy `collection` route group at or below 60 KiB gzip, the lazy `decks` route group at or below 120 KiB gzip, the lazy `analytics` route group at or below 60 KiB gzip, and the lazy `playtest` route group at or below 80 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs, and MUST NOT place a playtest session handle in Local Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`; system mode removes it. The only permitted Session Storage entry is `grimoire:playtest`, holding JSON with exactly a deck identifier and a playtest session handle; the handle is an owner-bound lookup key, not a credential or session material.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, admin, collection, decks, analytics, and playtest JavaScript remain within their gzip budgets, and every emitted deck, analytics, and playtest chunk belongs to a budgeted group

#### Scenario: Inspect browser storage
- **WHEN** any release browser test completes
- **THEN** Local Storage holds at most the `grimoire:theme` entry with a permitted value, Session Storage holds at most the `grimoire:playtest` entry with exactly a deck identifier and a session handle, IndexedDB is empty, storage and the current URL contain no identity secret or token material, and the URL contains no playtest session handle
