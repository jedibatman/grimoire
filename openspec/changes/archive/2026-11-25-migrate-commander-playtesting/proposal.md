## Why

The app has no Commander playtester. The old app (readable at the `phoenix-final` tag) let the owner pick three opponent decks, read grouped readiness blockers, start a four-seat table, and play the `p1` seat against three deterministic AI seats; it also ingested rulesets and banlists and reported capability coverage. Umbrella task 5.7 brings this to the app for the approved single local web process (gate G8) and must prove session, concurrency, security, expiry, restart-loss, and browser evidence.

**Status: re-scoped 2026-11-24.** The rules library (`port-mtg-rules-kernel`) archived on 2026-11-24, and the owner's direction of 2026-11-23/24 replaced golden comparison, adoption, and migration-era naming with ported behavior tests, create-or-verify persistence, and a one-time import. Task 1.6 reviews the re-scope. Apply waits only on named `migrate-decks-and-import` tasks (design Decision 2). A playtest survives a browser reload but never a server restart (owner decision OD-1, 2026-11-21).

## What Changes

- Add a `Playtesting` feature that keeps playtest sessions in memory inside the one `web` process:
  - opaque, owner-bound session handles;
  - per-session serialization with an expected state hash and an idempotency key on every command;
  - a 2-hour idle expiry and a 12-hour absolute lifetime;
  - per-user and global caps.

  A restart loses every session by design, while a browser reload resumes a live session from a handle kept in Session Storage. The worker and one-shot modes host none.
- Serve the playtester over plain request and response JSON on session-protected `/app-api/playtests/**` routes with antiforgery and Problem Details. AI seats advance inside the human's command, so the server never pushes.
- Build the playtest code on the rules library's public surface: the snapshot adapter with deck and session fingerprints on `CanonicalHash`, readiness, the session state with viewer-scoped read models and a redacted action log, the deterministic AI policy with `SeededRank` tie-breaks, and replay. The old tests become .NET and Vue behavior tests; every deliberate difference is listed in design Decision 14. Seeds are 128 server-generated random bits (design OD-2).
- Own the ruleset tables and banlist writes (owner decision, 2026-11-20):
  - an `mtg_rulesets`/`mtg_rule_entries` shape step at order 900 that creates or verifies the v1 shape;
  - a `rules-ingest` command on the library's parser;
  - a `banlist-ingest` command over a documented JSON file format;
  - latest-completed ruleset selection;
  - one grant list on the rules shape step: `SELECT` and `INSERT` on the ruleset tables and `INSERT` on the banlist tables, beside the deck step's banlist `SELECT`.
- Import the owner's ruleset rows once through a `rules` table group in `tools/data-import/`; the banlist tables import in the decks change's `banlists` group. This is the last change that imports a group, so it then deletes the tool (task 7.4).
- Add both coverage modes (selected table and Commander catalog) as a read-only `playtest-coverage` runtime mode. The catalog mode reads a new Catalog stream of Commander-legal card facts.
- Add a lazy Vue `playtest` feature at `/decks/:id/playtest`, a sibling of the deck workspace, which links to it, with an 80 KiB lazy bundle budget.
- Add playtest diagnostics in event block 2100–2199 and a configuration check that Compose runs exactly one `web` instance.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the umbrella-assigned capability plus the five named below. -->

### Modified Capabilities

- `commander-playtesting`: adds the single-process session store, its expiry and caps, command ordering and idempotency, the browser transport and ownership boundary, readiness inputs and the adapter, deterministic fingerprints with AI tie-breaks and replay, reload resume, wire redaction, and the resource budget. It modifies the baseline "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI" so a reload resumes a live session while a restart still discards it.
- `mtg-rules-capabilities`: adds ruleset persistence with the `rules-ingest` command, the `banlist-ingest` command, and both coverage modes.
- `modern-dotnet-platform`: adds the `Playtesting` feature's ownership of sessions, the ruleset tables, and the banlist write path, modifies the decks change's "Decks Feature Owns Deck Persistence" so the banlist `INSERT` comes from this change's rules shape step, and adds `PlaytestingDbContext`, the ruleset tables, and the three modes to "Explicit Persistence Ownership" (task 9.1).
- `deck-management-and-import`: modifies the decks change's "Commander Banlist Read Access" so banlist writing belongs to the `banlist-ingest` mode, while the `Decks` feature still never writes either table.
- `vue-frontend-application`: adds the playtester experience and modifies the bundle-budget and browser-storage requirement to add the `playtest` group and the one Session Storage entry.
- `delivery-and-operability`: adds playtest diagnostics, the single-web-process rule, and the three operator commands; removes "One-Time Data Import" and drops the tool from "Repeatable Local Topology", "Canonical Naming Guard", and "Local Reset and Recovery Boundaries" (task 7.4); adds the three playtest modes, and the account modes it omitted, to "Release-Shaped Image" (task 9.1).
- `identity-and-access`: adds `rules-ingest` and `banlist-ingest` to the writing one-shot modes of "Identity Persistence And Database Guard", and rewords its data-import scenario now that the tool is gone (task 9.1).

The MODIFIED deltas of requirements the decks change adds are valid only because `migrate-decks-and-import` archives first.

## Impact

- **Backend:**
  - **`Features/Playtesting`:** new. It owns the session store, the adapter, readiness, the session and AI code, ruleset persistence, the banlist writer, the ingest and coverage commands, and the `/app-api` transport.
  - **`Features/Decks`:** consumed through its published construction reader, Commander validation contract with its explicit-input form, and banlist reader, frozen in decks task 3.1. Playtesting never reads `DecksDbContext`.
  - **`Features/Catalog`:** gains two published contracts in new files only: a Commander-legal card-facts stream and an Oracle-name lookup for banlist resolution. Deck card facts come from the decks change's `ICatalogDeckCards`, including its withheld legalities.
  - **`Infrastructure`:** the rules shape step registered at `MigrationStepOrder.RulesShape = 900` with its grants and facts, after decks task 4.2; `DiagnosticEvents.Playtesting.cs`.
- **Dependencies:** no new package. `Grimoire.Server` references `Grimoire.GameRules` from decks task 3.1; `Playtesting` is its second permitted consumer.
- **Frontend:** a `playtest` feature with one route, a link from the deck workspace, a `playtest` bundle group, and one Session Storage entry.
- **Data:** two ruleset tables created or verified by `migrate`, the owner's ruleset rows imported once, and inserts into the two banlist tables. Session state is never persisted.
- **Stack:** `pnpm rules:ingest`, `pnpm banlist:ingest`, and `pnpm playtest:coverage` as one-shot `web` containers; ingest files come from the existing `/imports` directory.
- **Validation:** ported behavior tests, seeded walks with replay, an adversarial concurrency suite, expiry and cap tests on a fake clock, restart-loss proof in process and against the `web` container, wire-redaction checks, resource budgets, and browser accessibility and journeys.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/development.md`, and `docs/operations/operations.md`.
- **Unchanged:** the public `/api/v1` surface and the rules library.
