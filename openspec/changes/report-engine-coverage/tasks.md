Status: drafted 2026-12-01, reconciled with the 4a draft, and revised after plan review rounds 1 to 3, a final cross-change review, and a closing verification with no material findings, all recorded in the design. Plan review is closed; the plan awaits the Repository Owner's approval. Structural, estimate 8. Sequenced after roadmap entry 4a, `switch-bundles-to-compiled-cards`, which must be archived before slice A starts, and before `add-mechanic-glossary`. One contributor writes at a time and the orchestrator commits (design Decision 12). The write set is `src/backend/Grimoire.GameRules/Compilation/SupportManifest.cs` (4a's support manifest model: `SupportManifest`, `SupportManifestParse`, and the parsed row and face types) and `tests/Grimoire.GameRules.Tests/**`, including `PublicSurface.txt` (slice A, face reasons only), `src/backend/Grimoire.Server/Features/Catalog/**`, `src/backend/Grimoire.Server/Grimoire.Server.csproj`, `src/backend/Grimoire.Server/Infrastructure/Diagnostics/**`, `src/backend/Grimoire.Server/openapi/**`, `tests/Grimoire.Server.Tests/**`, `tests/Grimoire.Server.IntegrationTests/**`, `Dockerfile`, `.dockerignore`, `scripts/stack/stack.mjs` and `scripts/stack/stack.test.mjs` (slices B and D), `src/frontend/**` and `tests/Fixtures/catalog/rules-support.supplement.sql` (slice E), `README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, and `scripts/rules-coverage/README.md` (slice F), plus this change's directory; the archive also writes the touched main specs. No other feature, and not `tests/Fixtures/catalog/catalog.v1.data.sql`, is edited. Before each slice commit, run `pnpm validate` and `pnpm check:naming`, and commit the slice with its evidence and ticked tasks.

## 1. Plan Approval (Orchestrator)

- [ ] 1.1 Run `pnpm exec openspec validate report-engine-coverage --strict` and `pnpm run check:openspec`, and inspect the `--deltas-only` output
- [ ] 1.2 Check the design against what 4a actually lands: the published members its design Decision 9 lists, `SupportManifest.Assess` and its four results and staleness rule, `CapabilityBundle.Decide` and `CardSupportDecision`, the startup manifest load, the tier, tier-reason, and capability-unsupported-reason sets, the v2 manifest fields, its `Catalog` loader contract and availability names, its event ids, its synced `modern-dotnet-platform` read surface for `Catalog` (design Decision 1's table, including whether its published reason sets include `CapabilityUnsupportedReasons.All`) and that its startup manifest load completes before the web host serves requests, its synced `delivery-and-operability` text (this change's "Structured Redacted Local Diagnostics" delta must equal 4a's text plus only the 1510–1519 bullet text and scenario), how its not-lowerable keyword reasons carry a keyword entry's capabilities (design Decision 4), and the library path of `SupportManifest`, correcting slice A's write-set path to it; correct any name, id, or member that differs in design Decisions 1, 2, 4, 12, and 13, the label table, and the deltas; stop for the owner if a difference changes behavior
- [ ] 1.3 Run independent plan review of the proposal, the deltas, the design, and this ledger against the catalog, rules library, frontend, and OpenSpec main specs and 4a's change; fix and rereview material findings until none remain; record each round, including the no-further-material-feedback closeout, in design Plan Review Evidence
- [ ] 1.4 Confirm with the owners of 5a (`show-card-rules-overlay`) and `add-mechanic-glossary` that design Decisions 9 and 10 hold, or record the agreed change in each design
- [ ] 1.5 Get the Repository Owner's approval of the plan and commit it

## 2. Slice A: Face Reasons On The Parsed Manifest

- [ ] 2.1 Add read-only face reasons (code, capability or null, detail or null, UTF-16 start and end or null, in file order) to each face of `SupportManifest`'s parsed row; change no tier, outcome, digest, version, or grant
- [ ] 2.2 Add the library tests of design Decision 11: face reasons against the committed manifest for every reason code present, a multi-face card, and a card-level reason on face 0
- [ ] 2.3 Update `PublicSurface.txt`; run the library test project and confirm `SupportManifestTests` and the playtest walks pass unchanged
- [ ] 2.4 Independent implementation review of slice A, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 3. Slice B: Labels And Per-Card Read

- [ ] 3.1 Map 4a's `ICatalogSupportManifest` availability to the reasons of design Decision 1
- [ ] 3.2 Add the `Catalog` mapping from `DeckCatalogCardFacts` to `CatalogCardFacts` and hold it equal to `DeckCatalogCardFactsMapping` in the integration mapping tests
- [ ] 3.3 Embed `scripts/rules-coverage/data/capability-taxonomy.json` in `Grimoire.Server.csproj`; copy that file into the `Dockerfile` publish stage before `dotnet publish`; re-include it in `.dockerignore`; update `scripts/stack/stack.test.mjs` for the new allowlist line while keeping its seed-bundle assertions
- [ ] 3.4 Add the taxonomy reader and the label table over the three published code sets, with characteristic-prefix labels (design Decision 4)
- [ ] 3.5 Add the per-card read: one card's facts through the query `ICatalogDeckCards` uses and its stored Commander legality in the same transaction, 4a's `CapabilityBundle.Decide`, assessment and not-assessed reason, effective tier, catalog blocker, tier reasons and face reasons with excerpts when current, and blockers in their two groups when current and not granted (design Decisions 2 to 4)
- [ ] 3.6 Add the unit tests of design Decision 11 for availability mapping, the committed manifest and taxonomy, label totality, per-card status for each decision, and blockers
- [ ] 3.7 Measure the per-card read p95 and record it in design Implementation Evidence; stop for the owner on a budget miss
- [ ] 3.8 Independent implementation review of slice B, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 4. Slice C: Format Snapshot

- [ ] 4.1 Verify assumption A3 by listing every writer of `catalog_oracle_cards`, and record the result; if a writer outside a completed import exists, stop and revise design Decision 5 before continuing
- [ ] 4.2 Add the facts stream of every card legal in at least one format, with stored legalities and the latest completed import identifier, in one read-only `REPEATABLE READ` transaction
- [ ] 4.3 Add the snapshot builder (per-card keywords, legal formats, decisions, and tiers; per-format counts with verified as a subset of covered, the two ranked blocker groups, ordered per-status lists with each entry's first three blockers) and `IRulesSupportReads`
- [ ] 4.4 Add the lifecycle of design Decision 5: a background build started by the web host's Catalog hosted service after the manifest loads; at most one build in flight, on the host's stopping token, keyed by the import identifier its transaction read; waiters accept a snapshot at least as new as the import they observed; failures remembered per identifier with 30-second backoff doubling to 15 minutes; `42501` answered as catalog-unavailable, other failures as `snapshot_failed`
- [ ] 4.5 Add events 1510 and 1511 in `DiagnosticEvents.CatalogRulesSupport.cs` with the sub-block bounds in `DiagnosticEvents.Operations.cs` (design Decision 13)
- [ ] 4.6 Add the unit tests of design Decision 11 for aggregation and lifecycle
- [ ] 4.7 Measure the build time, aggregate and list read p95, and memory growth over the full committed catalog in `grimoire-validate`, and record them with machine load in design Implementation Evidence; stop for the owner on a budget miss
- [ ] 4.8 Independent implementation review of slice C, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 5. Slice D: Routes And Contracts

- [ ] 5.1 Map the four browser routes under the authenticated-session policy and the four bearer routes under `catalog:read`, as literal routes, with the order of checks, parameters, and problem types of design Decision 6
- [ ] 5.2 Declare response types, problem types, and parameters so both OpenAPI documents describe the operations; regenerate the committed public document and the generated browser schema
- [ ] 5.3 Add the new routes to the anonymous browser-route and tokenless public-route checks in `scripts/stack/stack.mjs`, with `scripts/stack/stack.test.mjs` coverage
- [ ] 5.4 Add the integration and contract tests of design Decision 11, including the agreement test against `ICardCapabilitySupport`, the withheld-legality test, `snapshot_failed` on both transports, the display dates, and the public-surface enumeration
- [ ] 5.5 Independent implementation review of slice D, with the pipeline and auth boundary of every new route stated in the review notes (AGENTS.md); fix and rereview until no material findings remain; commit

## 6. Slice E: Frontend

- [ ] 6.1 Add the adapter functions and type aliases to `src/frontend/src/api/catalog.ts` with their unit tests
- [ ] 6.2 Add `RulesSupportRegion.vue` and the detail badge ("Rules: Verified", "Rules: Covered", "Rules: Not supported") to the Oracle and print detail routes (design Decision 8), with stable reason ids
- [ ] 6.3 Add the overview and format routes and views, URL state for `status`, `blocker`, and `page`, and the "Rules Support" navigation link
- [ ] 6.4 Add the Vitest suites of design Decision 11
- [ ] 6.5 Check which deck catalog supplement cards the committed manifest reports `current` for each tier; add `tests/Fixtures/catalog/rules-support.supplement.sql` with byte-for-byte seed copies only for a `covered` card and any tier with no current card, load it from `src/frontend/e2e/support/stack.ts` after the deck catalog supplement, and leave `tests/Fixtures/catalog/catalog.v1.data.sql` untouched; add the Playwright journeys and the accessibility matrix entries of design Decision 11
- [ ] 6.6 Run the frontend check and the release-mode end-to-end suite; record the catalog route group's gzip size before and after in design Implementation Evidence
- [ ] 6.7 Independent implementation review of slice E, including keyboard and screen-reader passes at 390 and 1440 pixels, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 7. Slice F: Documentation And Evidence (Orchestrator)

- [ ] 7.1 Update `README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, and `scripts/rules-coverage/README.md` as design Decision 13 lists; run `pnpm run check:docs`
- [ ] 7.2 Map every added and modified requirement and scenario to a passing test in design Implementation Evidence
- [ ] 7.3 Open the overview and three card details in `grimoire-validate` and record the figures shown for three formats next to the manifest header's tier counts; then run a catalog refresh there and record the stale count per format
- [ ] 7.4 Record in design Implementation Evidence the roadmap's area 15 per-change evidence items 1 to 8 (estimate 8, structural; actual effort as hindsight points and commit count; capabilities added, split, merged, or found unneeded; D5 or deck-map corrections; staples and milestone decks unlocked, none predicted; performance p95 with machine load; productions, templates, and tier moves, none expected; walk, AI policy, and fingerprint effects, none expected), for `add-mechanic-glossary`'s checkpoint 3
- [ ] 7.5 Run `pnpm validate` and `pnpm check:naming`
- [ ] 7.6 Independent implementation and evidence review across all slices, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 8. Archive

- [ ] 8.1 Rebase on the current main specs; if a touched main spec changed since the plan was approved, reconcile the deltas and rerun strict validation and `pnpm run check:openspec`
- [ ] 8.2 Rehearse the archive in a throwaway worktree
- [ ] 8.3 Archive with normal spec sync, strip any trailing blank line from the synced main specs, rerun the governance, documentation, and naming checks, and commit the archive move with the main-spec changes
