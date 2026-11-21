## Why

Phoenix still owns the Commander playtester. It lives inside the `/decks/:id` LiveView: the owner picks three opponent decks, reads grouped readiness blockers, starts a four-seat table, and plays the `p1` seat against three deterministic AI seats. The authoritative game sits in the LiveView process's assigns, so a page remount or a restart loses it. The ruleset tables, the banlist writer, and the coverage command also stay in Phoenix. The target has none of this. Umbrella task 5.7 moves it to the target for the approved single local web process (gate G8) and must prove session, concurrency, security, expiry, restart-loss, and browser evidence.

**Status: draft.** Apply is gated on `port-mtg-rules-kernel` (5.6) and `migrate-decks-and-import` (5.5). Design Decision 2 names the parts that start earlier. The Repository Owner decided on 2026-11-21 that a playtest survives a browser reload but never a server restart (design OD-1).

## What Changes

- Add a `Playtesting` feature that keeps authoritative playtest sessions in memory inside the one target web process:
  - opaque, owner-bound session handles;
  - per-session serialization with an expected state hash and an idempotency key on every command;
  - a 2-hour idle expiry and a 12-hour absolute lifetime;
  - per-user and global caps.
  
  A restart loses every session by design, while a browser reload resumes a live session from an opaque handle kept in Session Storage (Repository Owner decision OD-1, 2026-11-21). The worker and one-shot modes host none.
- Serve the playtester over plain request and response JSON on session-protected `/app-api/playtests/**` routes with antiforgery and Problem Details, outside the Decks prefix. AI seats advance inside the human's command, so the server never has to push. There is no server-sent events stream, WebSocket, or polling (design Decision 4).
- Port the Phoenix playtest glue onto the rules kernel's public surface:
  - the snapshot adapter with its own canonicalizer, deck fingerprints, and session fingerprint;
  - readiness;
  - the session state with its viewer-scoped read models and redacted action log;
  - the deterministic AI policy with its tie-break hash;
  - replay.
  
  Prove byte-identical fingerprints, hashes, read models, and AI choices through an extension of the kernel's golden export.
- Take over the ruleset tables and banlist writes (Repository Owner decision, 2026-11-20):
  - an exact `mtg_rulesets`/`mtg_rule_entries` shape step at order 900, after analytics at 850;
  - a `rules-ingest` command on the kernel's pure parser;
  - a `banlist-ingest` command over a documented JSON file format;
  - latest-completed ruleset selection;
  - one grant list on the rules shape step: `SELECT` and `INSERT` on the ruleset tables and `INSERT` on the banlist tables, beside the deck step's banlist `SELECT`.
- Add both coverage command modes (selected table and Commander catalog) as a read-only `playtest-coverage` runtime mode. The catalog mode reads a new Catalog projection of Commander-legal card facts.
- Add a lazy Vue `playtest` feature at `/decks/:id/playtest`, a sibling of the deck workspace, which links to it. It renders the opponent picker, grouped blockers, the table, legal actions with their published choices, and the action log, with an 80 KiB lazy bundle budget.
- Add playtest diagnostics in event block 2100–2199 and a topology check that the target Compose project runs exactly one `target-web` instance.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the umbrella-assigned capability plus the five named below. -->

### Modified Capabilities

- `commander-playtesting`: adds target requirements for the single-process session store, its expiry and caps, command ordering and idempotency, the browser transport and ownership boundary, readiness inputs, parity with the reference, wire redaction, and the resource budget. It modifies the baseline "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI" so a target reload resumes a live session (OD-1), while the reference's remount behavior and every restart still discard it. The other baseline requirements are stack-neutral and stay as written.
- `mtg-rules-capabilities`: adds target requirements for ruleset persistence and the rules-ingest command, the banlist-ingest command, and both coverage command modes. The baseline provenance and coverage requirements stay stack-neutral; the kernel child's deltas are untouched. The umbrella row for this child gains this capability in the planning commit.
- `modern-dotnet-platform`: adds the `Playtesting` feature's ownership of sessions, the ruleset tables, and the banlist write path, and modifies the `Decks` persistence requirement from `migrate-decks-and-import` so the banlist `INSERT` comes from this child's rules shape step. The umbrella row for this child gains this capability in the planning commit.
- `deck-management-and-import`: modifies the `migrate-decks-and-import` requirement "Target Commander Banlist Read Access" so the web role may insert banlist rows for `banlist-ingest`, granted by this child's rules shape step, while the `Decks` feature still never writes them. The umbrella row for this child gains this capability in the planning commit.
- `vue-frontend-application`: adds the playtester experience and modifies the bundle-budget and browser-storage requirement to add the `playtest` group and the one Session Storage handle entry. The umbrella row for this child gains this capability in the planning commit.
- `delivery-and-operability`: adds playtest diagnostics, the single web process topology, and the three new operator commands. The umbrella row for this child gains this capability in the planning commit.

## Impact

- **Backend:**
  - **`Features/Playtesting`:** new. It owns the session store, the adapter, readiness, the session and AI ports, ruleset persistence, the banlist writer, the coverage and ingest commands, and the `/app-api` transport.
  - **`Features/Decks`:** consumed through its published construction reader with Commander deck summaries, Commander validation contract with its explicit-input form, and banlist reader. These were added to the `migrate-decks-and-import` draft as a reviewed handoff revision on 2026-11-21, before its contract-freeze task 4.1 (design Decision 1). Playtesting never reads `DecksDbContext`.
  - **`Features/Catalog`:** gains two published contracts in new files only: a Commander-legal card-facts projection and an exact Oracle-name lookup for banlist resolution.
  - **`Infrastructure/Persistence`:** gains the `RulesShape = 900` order constant, the grants, and the fact-check entries, registered only after the Decks Slice 3 commit (decks task 3.4).
- **Dependencies:** no new package, backend or frontend. `Grimoire.Server` already references `Grimoire.GameRules` from `migrate-decks-and-import`; the `Playtesting` feature becomes its second permitted consumer.
- **Frontend:** a `playtest` feature with one route, a link from the deck workspace, a `playtest` bundle group, and one Session Storage entry holding the opaque session handle.
- **Data:** two ruleset tables created or adopted in the target database's `public` schema, plus inserts into the two banlist tables. Session state is never persisted; the browser keeps only the opaque handle. Nothing touches the preserved database.
- **Sequencing:** the session store, the ruleset shape, and the Problem types start right after plan approval; the step registration, with its one grant list, waits for the Decks Slice 3 commit. The adapter, session, and AI ports compile against the rules kernel's task 2.6 surface. The adapter, readiness, coverage, and targeted session goldens wait for the kernel's task 3.6 commit, and the AI and walk goldens for its task 4.5 commit. Readiness, start, and the banlist writer wait for the `migrate-decks-and-import` contract commits. This change archives after both prerequisites. Shared generated files follow the umbrella one-editor-at-a-time rule.
- **Validation:** golden parity against Phoenix for the adapter, readiness, read models, AI decisions, and replay; an adversarial concurrency suite; expiry and cap tests on a fake clock; restart-loss proof in process and against the Compose `target-web` container; redaction checks on the wire JSON; resource budgets; and browser accessibility and journeys.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and `docs/operations/target-operations.md`.
- **Unchanged:** the Phoenix code and the public `/api/v1` surface.
