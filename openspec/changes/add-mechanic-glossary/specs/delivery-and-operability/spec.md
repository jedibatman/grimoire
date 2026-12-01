## MODIFIED Requirements

### Requirement: Playtest Diagnostics
The application SHALL emit playtest diagnostics as structured events in the reserved block 2100–2199: 2100–2119 for the session store (start, end by reason, capacity refusal, sweep, and live count), 2120–2149 for commands (applied, rejected by reason, state conflict, stale, reused command, replayed, and AI advance with steps and stop reason), 2150–2169 for readiness and start, and 2170–2199 for the rules shape step and the rules text shape step (2170–2179) and the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes (2180–2199). Events MAY carry the event identifier, elapsed time, outcome codes, counts, the AI policy and capability versions, and a 12-hexadecimal-character prefix of the session fingerprint. Events and request logs MUST NOT carry session identifiers, deck identifiers or names, seeds, card names or identifiers, action identifiers, choice values, state hashes, read models, rules text, a URL beyond its host, or a file path beyond its base name.

#### Scenario: Play a session with diagnostics captured
- **WHEN** a browser journey starts a session, acts, hits a stale deck, and ends
- **THEN** each step emits its event in the 2100–2199 block, and a scan of all captured output finds no session identifier, deck identifier, seed, card name, or state hash

#### Scenario: Migrate and ingest with rule text diagnostics captured
- **WHEN** `migrate` creates the rules text shape and `rules-ingest --file` then stores a synthetic edition with text while diagnostics are captured
- **THEN** the rules text shape step's events fall in 2170–2179, the ingest's completion event carries counts and outcome codes only, and no event carries a rule body, an example, or a file path beyond its base name
