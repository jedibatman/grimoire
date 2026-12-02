## Why

The rules engine now knows, card by card, whether it can play a card: the committed support manifest (`src/catalog-seed/mtg/rules_support_manifest.jsonl`) gives every Commander-legal card in the seed a support tier, `not_supported`, `covered`, or `verified`, with closed reason codes and the productions and capabilities that block it. Nobody can see that inside the app. The owner reads it today by grepping an 18 MB JSON Lines file, and has no way to ask "how much of Modern does the engine cover, and what blocks the rest?"

The owner wants two views, both visible to every signed-in user:

1. **Per card.** On the Oracle detail page, the card's tier and, when it is not covered, why, in plain language: the tier reason codes plus the production and capability names that block it.
2. **Per format.** A page in the main navigation listing each format with its legal cards, covered cards, the covered percentage, and the top blockers, with a way to open the covered and uncovered cards of a format.

**Status: drafted 2026-12-01 and plan-reviewed against the 4a draft; the Repository Owner approved building it on 2026-12-02; reconciled with 4a as built on 2026-12-02, with the owner's task 1.2 decision recorded and plan review closed (design Plan Review Evidence).** Kind and estimate: structural, estimate 8 (set by 4a's Decision 13), outside the cumulative D2 totals. Roadmap placement, set by 4a's checkpoint 2 (its design Decision 13): entry 4a `switch-bundles-to-compiled-cards`, then this change, then `add-mechanic-glossary` (which carries checkpoint 3), then 4b `cover-capability-ready-cards`, 5 `route-effects-through-handlers`, and 5a `show-card-rules-overlay` (which carries checkpoint 4).

**Sequencing note (2026-12-01):** `add-collection-import` ran at the same time as the rules-engine changes, with ownership split by file, and archived on 2026-12-02 as `archive/2026-12-02-add-collection-import`. Its design Decision 15 records the files it owned and the shared files where each change added only its own lines.

- **Depends on 4a.** Before 4a, tiers are recorded but never granted. 4a makes bundles grant support only through its published per-card decision, `CapabilityBundle.Decide` (the `SupportManifest.Assess` result plus snapshot blockers), adds the `verified` tier, moves the manifest to `rules-support-manifest-v2`, judges staleness on face count, text, tree, outcome, and records digests, puts the one manifest loader in `Catalog` behind `ICatalogSupportManifest`, loaded at web host startup, and carries the `modern-dotnet-platform` change that lets `Catalog` use the manifest model, `CatalogCardFacts`, `Decide`, and the reason sets. This change builds on all of that and adds no second loader or predicate.
- **Feeds the glossary.** `add-mechanic-glossary` takes its engine status and coverage counts from this change's support data (design Decision 10).
- **Precedes 5a.** 5a adds a rule-number overlay to the same Oracle detail route and reuses this change's support read and badge (design Decision 9).

Orchestrator decisions on the open choices: the badge stays on the card detail routes, and result-list badges are a non-goal; the bearer routes reuse `catalog:read`; cards that are not Commander-legal show as `not_assessed`; format requests wait for a shared snapshot build rather than polling; capability blockers rank apart from other blockers.

## What Changes

- **The bundle's own per-card decision.** Each card's status comes from 4a's `CapabilityBundle.Decide`, the per-card decision `CapabilityBundle.Compile` applies: the `Assess` result plus the snapshot's catalog blocker. A card counts as covered exactly when that decision grants it, so the badge equals what a playtest grants.
- **Face reasons for callers.** 4a's parsed manifest exposes tier reasons but not face reasons. The library adds, read-only, each row's face reasons (code, capability, detail, span).
- **Aggregate by format in memory.** For each of the thirteen formats in the catalog's legality list: legal cards (`legal` or `restricted`), covered (with verified as a subset), not supported, stale, not assessed, capability blockers (one per named capability) and other blockers (including keywords the engine cannot run yet) ranked separately. Each card's keywords, legal formats, and decision stay available to the glossary through an internal interface. Cards are counted by Oracle ID, never by face, and only cards legal in at least one format are read. The aggregate is one immutable snapshot per latest completed catalog import; the web host starts its build in the background after startup, requests wait for the one build in flight, and a failed build is remembered with backoff.
- **Plain-language labels.** The server owns one label per code in the library's published tier-reason, compilation-reason, and capability-unsupported-reason sets, held total by a test. Capability names come from the committed capability taxonomy, compiled into the server as an embedded resource.
- **Routes.** Four reads on both catalog transports: `/app-api/catalog/mtg/...` under the authenticated-session policy, and `/api/v1/catalog/mtg/...` under `catalog:read`:
  - `GET .../cards/{id}/rules-support`
  - `GET .../rules-support/formats`
  - `GET .../rules-support/formats/{format}`
  - `GET .../rules-support/formats/{format}/cards?status=&blocker=&page=`
- **Generated contracts.** Both OpenAPI documents, the committed public document, and the generated browser schema gain the operations. The stack's anonymous and tokenless route checks cover them.
- **Diagnostics.** Two catalog events for snapshot builds, 1510 and 1511, beside 4a's support manifest events 1500 and 1501.
- **Vue.** A tier badge ("Rules: Verified", "Rules: Covered", or "Rules: Not supported") and a "Rules Support" region on the Oracle and print detail routes, a "Rules Support" link in the primary navigation, a format overview at `/catalog/mtg/rules-support`, and a format page with the card drill-down at `/catalog/mtg/rules-support/:format`. All of it is keyboard and screen-reader accessible, usable at 390 pixels, and inside the catalog route group's budget.

Non-goals: a second manifest loader, tier badges or a tier filter in catalog search results, assessing cards that are not Commander-legal, the rule-number overlay (5a), and the glossary itself.

## Capabilities

### New Capabilities

<!-- None. Rules support reporting is catalog read behavior plus its API and UI. -->

### Modified Capabilities

- `catalog-management`: adds "Card Rules Support Read Model": reading 4a's loader, per-card status through the library's decision, format aggregation, blockers, labels, and the snapshot lifecycle.
- `mtg-rules-capabilities`: adds "Support Manifest Face Reasons For Callers".
- `public-api`: adds "MTG Card Rules Support Contract"; modifies "Bounded Public REST Surface" (four operations) and "JSON Envelopes and Error Outcomes" (the card list returns `data` and `meta`, and the support-unavailable outcome).
- `modern-dotnet-platform`: modifies "Catalog Read Feature" (the four browser routes and the support-unavailable outcome). 4a's deltas already let `Catalog` use the library members this change needs.
- `delivery-and-operability`: modifies "Structured Redacted Local Diagnostics" (rules support snapshot events in the catalog block).
- `vue-frontend-application`: adds "Rules Support Experience".

## Impact

- **Rules library:** `src/backend/Grimoire.GameRules/Compilation/**` adds read-only face reasons to the parsed manifest row; `tests/Grimoire.GameRules.Tests/PublicSurface.txt` changes in the same commit. No tier, outcome, bundle, digest, or version changes.
- **Backend:** `Features/Catalog/**` gains the taxonomy reader, the label table, the per-card read, the snapshot builder, the routes, and their transports, all reading 4a's `ICatalogSupportManifest`. `Grimoire.Server.csproj` embeds the taxonomy. `Infrastructure/Diagnostics` gains the snapshot events. `Accounts`' `PublicApiFailures` gains an optional `errors.reason` on its service-unavailable writer, with existing callers unchanged. No other feature changes.
- **Data and schema:** none. No table, shape version, grant, or migration changes.
- **Image:** `Dockerfile` copies the taxonomy file into the publish stage, and `.dockerignore` re-includes that one file.
- **Identity:** no new scope, policy, client, or role.
- **Frontend:** `src/frontend/src/api/catalog.ts` and the generated schema, `src/frontend/src/features/catalog/**`, the primary navigation in `src/app/AppShell.vue`, `src/frontend/src/api/problem.ts` (the new problem kinds), Vitest suites, including handler and navigation updates in the collection, product-event, and admin suites, Playwright journeys and accessibility matrix entries. The end-to-end journeys use the cards the existing catalog and deck fixtures already serve; no fixture SQL and not `src/frontend/e2e/support/stack.ts` changes.
- **Stack script:** `scripts/stack/stack.mjs` and its test add the new routes to the anonymous and tokenless checks.
- **Tests:** `tests/Grimoire.Server.Tests`, `tests/Grimoire.Server.IntegrationTests`, and `tests/Grimoire.GameRules.Tests`; new files that name the Legacy format join `formatNames.paths` in `scripts/naming/terms.json`.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, and `scripts/rules-coverage/README.md`.
- **Decision record 0002** holds: rule numbers only, never Comprehensive Rules text.
