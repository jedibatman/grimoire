## ADDED Requirements

### Requirement: Playtest Diagnostics
The application SHALL emit playtest diagnostics as structured events in the reserved block 2100–2199: 2100–2119 for the session store (start, end by reason, capacity refusal, sweep, and live count), 2120–2149 for commands (applied, rejected by reason, state conflict, stale, reused command, replayed, and AI advance with steps and stop reason), 2150–2169 for readiness and start, and 2170–2199 for the rules shape step and the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes. Events MAY carry the event identifier, elapsed time, outcome codes, counts, the AI policy and capability versions, and a 12-hexadecimal-character prefix of the session fingerprint. Events and request logs MUST NOT carry session identifiers, deck identifiers or names, seeds, card names or identifiers, action identifiers, choice values, state hashes, read models, rules text, a URL beyond its host, or a file path beyond its base name.

#### Scenario: Play a session with diagnostics captured
- **WHEN** a browser journey starts a session, acts, hits a stale deck, and ends
- **THEN** each step emits its event in the 2100–2199 block, and a scan of all captured output finds no session identifier, deck identifier, seed, card name, or state hash

### Requirement: Single Web Process And Playtest Commands
The Compose topology SHALL run exactly one `web` instance, because playtest sessions live in that process's memory, and the stack script's configuration check MUST fail when `web` declares `replicas` or `scale` other than one or when `worker` runs a mode that hosts the session store. The stack script MUST expose `rules-ingest`, `banlist-ingest`, and `playtest-coverage` through the package scripts `pnpm rules:ingest`, `pnpm banlist:ingest`, and `pnpm playtest:coverage`, each as a one-shot, removed `web` container that uses the web role and the writer or read-only guard policy of its mode. The two ingest commands MUST read files only from the server-local import directory `/imports`. The operations guide MUST state that a restart of `web` ends every playtest session.

#### Scenario: Scale the web service
- **WHEN** the Compose configuration declares more than one `web` instance
- **THEN** the configuration check fails and names the service

#### Scenario: Restart the web container mid-session
- **WHEN** `web` is restarted while a browser holds a playtest
- **THEN** the next playtest request answers `404` `playtest-session-not-found` and a new start succeeds

#### Scenario: Run a coverage report through the wrapper
- **WHEN** the operator runs `pnpm playtest:coverage --commander-catalog --json <path>`
- **THEN** the wrapper writes the report to the host path, and the container writes no file and no database row
