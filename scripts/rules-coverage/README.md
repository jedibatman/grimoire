# Rules Coverage Tracking

TL;DR: `staple-coverage.mjs` ranks the rules-engine capabilities the 300 most-played Commander staples and four milestone precon decks still need, from committed files alone. `pnpm check:rules-coverage` proves the committed outputs still regenerate byte for byte. Any change that lands a capability, changes which cards the rules library supports, or replaces the catalog seed must refresh the data here in the same change. The main-spec requirement "Maintained Staple And Milestone Deck Coverage Tracking" in `openspec/specs/mtg-rules-capabilities/spec.md` sets that duty.

The tool and its data were promoted unchanged from the archived `analyze-rules-engine-architecture` analysis (`openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/`). Its design, Decisions 6, 8, 16, and 17, explains the method, and its `analysis/target-architecture.md` holds the roadmap. The archived copies are history: never edit them, and never read them as inputs.

## Files

All data lives in `data/`. Every file the tool writes is in sorted-key form with a trailing newline. The hand-edited taxonomy and maps keep their own key order.

| File | What It Holds | Written By |
| --- | --- | --- |
| `capability-taxonomy.json` | The capabilities: ID, kind, name, a one-line definition, rule numbers, prerequisites, effort, and whether each is present | Hand |
| `staple-capability-map.json` | Each staple's absent capabilities, or `supported` | Hand |
| `deck-capability-map.json` | The same for each unsupported milestone-deck card that is not a staple | Hand |
| `milestone-decks.json` | The four precon decks by Oracle ID and count | `deck-extract`, then `deck-reseed` |
| `staple-support.json` | Each staple's support status and requirement codes from a coverage report | `extract` |
| `deck-support.json` | Each deck card's support status from a coverage report | `deck-extract` or `deck-support` |
| `inputs.json` | The pins: digests of the seed, its manifest, the six inputs above, and the coverage report, plus provenance notes | `pin`, and the notes by hand |
| `staple-coverage.json` | Output: the staple ranking (the greedy steps, two sensitivity runs, the curve, demand) | `rank` |
| `deck-milestones.json` | Output: each deck's absent closure and points, the staple order, and the deck-first order | `deck` |

The data holds Oracle IDs, card names, capability IDs and definitions, rule numbers, mapping notes, and digests. It holds no Oracle text and no Comprehensive Rules text: no rule bodies or examples ([decision record 0006](../../docs/decisions/0006-local-rule-text-in-the-app.md)).

## Modes

Run `pnpm rules-coverage <mode>` from the repository root. Every path argument defaults to the committed files: the data under `--data <dir>` (default `scripts/rules-coverage/data`) and the seed under `src/catalog-seed/mtg/`. Any path can be overridden with `--seed`, `--manifest`, `--inputs`, `--support`, `--taxonomy`, `--map`, `--decks`, `--deck-support`, `--deck-map`, or `--out`.

| Mode | Reads | Writes |
| --- | --- | --- |
| `check` | The committed inputs and seed | Nothing. It regenerates both outputs in memory and compares their bytes with the committed files |
| `rank` | The seed, staple support, taxonomy, and staple map | `staple-coverage.json` |
| `deck` | The `rank` inputs, plus the milestone decks, deck support, and deck map | `deck-milestones.json` |
| `extract --variant V2 --coverage <report> --out <file>` | The seed and a catalog coverage report | A staple support extract |
| `deck-support --coverage <report>` | The milestone decks, the seed, and a catalog coverage report | `deck-support.json` |
| `deck-reseed` | The milestone decks and the seed | `milestone-decks.json`, re-resolved against the seed |
| `pin [--coverage <report>]` | Every input file, the seed and manifest, and the report if given | `inputs.json`: the digests, the manifest's counts and dates, and the report's capability version |
| `deck-extract` | MTGJSON deck files (ignored, owner-approved downloads only) | `milestone-decks.json` and `deck-support.json` for a deck swap |
| `gate` | An owner-collected EDHREC sample (ignored) | The staple-source statistics of the archived design Decision 5 |

`rank`, `deck`, `check`, `deck-support`, and `deck-reseed` refuse any input whose digest differs from its pin. They check the seed and manifest first. Exit codes:

- `0` success;
- `1` a refused input or a stale output;
- `2` a usage error;
- `3` `seed-mismatch:` the seed or its manifest differs from its pin. The seed was replaced without the Seed Refresh below.

## The Check

`pnpm check:rules-coverage` streams the committed seed once (about 4 seconds) and needs no stack, no database, and no ignored file. `pnpm test:scripts` runs it with the tool's other tests, so `pnpm validate` and CI fail when the tracking is stale.

## Refreshing After A Capability Or Support Change

A change must do this when it:
- adds, splits, merges, or removes a capability;
- lands a capability, which also means setting `present: true` in the taxonomy;
- changes a capability's effort or prerequisites;
- changes which cards the rules library supports.

The rules library supports a card only when the committed rules support manifest, `src/catalog-seed/mtg/rules_support_manifest.jsonl` (format `rules-support-manifest-v2`), rates it Covered or Verified. So any change whose manifest regeneration gains or loses a tier changes support, and it regenerates that manifest before step 2, because the coverage report reads the image's copy of it. The report's capability version (`versions.capabilities`) is `capabilities-` followed by a digest of every card's capability record, the unsupported cards, and the tiers, so any support change gives the report a new version, and two reports with the same version agree on support.

It commits inputs, pins, and outputs together.

1. **Edit the taxonomy** for the capabilities the change adds, lands, or re-estimates.
2. **Generate a fresh catalog coverage report** in the disposable `grimoire-validate` project only, never `grimoire-app`. Follow these guards:
   1. **Check the project first.** Run `pnpm status --profile validate`. If another session's containers are running, wait; do not reset or take over the project. If `migrate` refuses an existing `grimoire-validate` volume left by another branch, ask the owner before running `pnpm reset --profile validate`.
   2. **Bootstrap and report from this worktree.** Run `pnpm catalog:bootstrap --profile validate`, then `pnpm playtest:coverage --profile validate --commander-catalog --json .tmp/rules-coverage/commander-catalog-coverage.json`. Do not pass `--no-build`, so the image is rebuilt from this worktree just before the report.
   3. **Match the image IDs** (Docker 28 or later, for `--platform`). Record `docker image inspect --platform "linux/$(docker version --format '{{.Server.Arch}}')" grimoire-validate:local --format '{{.Id}}'` right after the bootstrap and again right after the report. The platform form gives the image's own manifest digest, which only changes when the image's content does. Without `--platform`, Docker's containerd image store answers the manifest list's digest, which changes on every build, even a fully cached one, because each build adds a new provenance attestation. If they differ, another session's build got in between: discard the report and rerun. After two mismatches with no other session active, record both IDs and ask the owner instead of looping. Record the report's capability version. With the catalog bootstrapped from the seed, no card should be unsupported for `support_manifest_unavailable`, `support_manifest_stale`, or `capability_not_assessed`; one that is means either the catalog was not bootstrapped from this seed (a completed full `default_cards` import, such as a Scryfall sync, makes `catalog:bootstrap` a no-op, so rerun it with `--force` or reset the project with the owner's approval) or the image's manifest is out of step with the seed (regenerate the manifest first). Discard the report in either case.
   4. **Stop.** Run `pnpm stop --profile validate` to stop the containers this run started.
3. **Regenerate the support extracts:**
   - `pnpm rules-coverage extract --variant V2 --coverage .tmp/rules-coverage/commander-catalog-coverage.json --out scripts/rules-coverage/data/staple-support.json`;
   - `pnpm rules-coverage deck-support --coverage .tmp/rules-coverage/commander-catalog-coverage.json`.
4. **Update the maps.** `deck` refuses until they agree with the support extracts:
   - a staple that became supported takes `supported: true` with an empty `requires`, and one that stopped being supported takes `supported: false` and lists its absent capabilities;
   - `deck-capability-map.json` holds exactly the unsupported milestone-deck cards that are not staples, so a deck card that became supported is removed from it, and one that stopped being supported is added and mapped;
   - a card whose blockers changed lists its absent capabilities, sorted, and none that another listed capability already needs.
5. **Re-pin.** Run `pnpm rules-coverage pin --coverage .tmp/rules-coverage/commander-catalog-coverage.json`. Then update the report's descriptive fields in `inputs.json` by hand: `coverageReport.headCommit`, `generatedAt`, the two image fields, and `supportedOfCommanderLegal`.
6. **Regenerate the outputs.** Run `pnpm rules-coverage rank`, `pnpm rules-coverage deck`, and then `pnpm check:rules-coverage`. `check` regenerates both outputs a second time, which meets the requirement's "twice".

## Seed Refresh

A change that replaces the committed seed under `src/catalog-seed/mtg/` runs, in this order:

1. `pnpm rules-coverage pin`;
2. `pnpm rules-coverage deck-reseed`;
3. `pnpm rules-coverage pin` again, because `deck-reseed` changed the milestone decks;
4. regenerate the rules support manifest, `src/catalog-seed/mtg/rules_support_manifest.jsonl`, with the command in `docs/development/development.md`, "Rules Library Tests". Until it does, `SupportManifestTests.ManifestsPinTheirSources` fails with its source-mismatch message, and a catalog report would show the new seed's changed cards as `support_manifest_stale` and its new cards as `capability_not_assessed`;
5. a fresh catalog report under the guards above;
6. `extract` and `deck-support`, as in step 3 of the refresh above;
7. the maps, against the new `staple-support.json` and `deck-support.json`:
   - in the staple map, add each card that entered the staple list and drop each card that left it, then map the newcomers. `rank` refuses until the map's Oracle IDs equal the list, so diff the map's Oracle IDs against `staple-support.json` to find the cards that entered or left;
   - in the deck map, add and map each unsupported deck card that left the staple list (its dropped staple-map entry usually gives its `requires`), and drop each one that entered it;
   - then apply any support changes as in step 4 of the refresh above. `deck` refuses until the deck map holds exactly the unsupported deck cards that are not staples;
8. `pin --coverage`;
9. `rank`, `deck`, and `check`.

`deck-reseed` refuses, writes nothing, and lists every problem when:
- a deck card leaves the seed;
- a deck card becomes banned;
- a commander stops being a commander candidate;
- two decks' identities collide.

Each of these is a deck swap, which needs the owner's approval and owner-approved MTGJSON downloads for `deck-extract` (archived design Decision 16). Stop the refresh and ask.

When the staple list and the support facts are unchanged, step 7 changes nothing and step 6 changes no support fact (both extracts still record the new report's digest and capability version), so re-pinning and regenerating is enough.

## Local Rules Reference

The rules library's tests declare the Comprehensive Rules numbers they check (`[Rule]`, described in `docs/development/development.md`, "Rules Library Tests"). An explicit check proves that every taxonomy anchor and every declared number exists in a current edition of the rules, and lists the anchored numbers an edition change touched. It reads a copy of the rules that the owner keeps locally and that Grimoire never commits.

1. **The owner downloads the rules by hand.** Wizards of the Coast's terms bar agents and scripts from reading its sites, so the owner downloads the Comprehensive Rules text file in a browser. Agents never fetch it or any rules page.
2. **Save it in the checkout that runs the check.** Save or copy it, never link it, into `.tmp/catalog-imports/` of that checkout. Each worktree has its own ignored `.tmp/`. The same file can feed `pnpm rules:ingest --file`.
3. **Run the check** with the edition date the owner gives:

   ```bash
   GRIMOIRE_RULES_FILE=.tmp/catalog-imports/<file> GRIMOIRE_RULES_EDITION=<yyyy-mm-dd> dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --show-live-output on --output detailed --filter-namespace '*RuleIndex*'
   ```

   To also compare against an older edition, add `GRIMOIRE_RULES_PREVIOUS_FILE=.tmp/catalog-imports/<older file>` and `GRIMOIRE_RULES_PREVIOUS_EDITION=<yyyy-mm-dd>`.

4. **Run the glossary drift check** on the same file and date:

   ```bash
   GRIMOIRE_RULES_FILE=.tmp/catalog-imports/<file> GRIMOIRE_RULES_EDITION=<yyyy-mm-dd> dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --show-live-output on --output detailed --filter-class '*GlossaryDriftCheck'
   ```

   It derives the glossary's mechanics from the edition (every 701.N and 702.N keyword rule, N of 2 or more) and compares them with the committed alias table, `src/backend/Grimoire.GameRules/Glossary/KeywordAliases.cs`, the engine's keyword table, and the keywords of every Oracle card in the committed seed, all under keyword equality (both sides lowered with `ToLowerInvariant`). It fails when an alias names no keyword rule, a keyword-table entry resolves to no mechanic directly or through an alias, or two keyword rules share a name. It never fails on its candidate report: seed keywords that resolve to no mechanic and either contain a mechanic's name (`contains`) or share an ending of at least four characters with it (`shares-an-ending`). Read the candidates when an edition or the seed changes, and add an alias only when the keyword rule's own text says the form is that mechanic. Ability words never become aliases.

The check accepts only a regular file of at most 10 MiB strictly inside `.tmp/catalog-imports/`, with no link from that directory down. The anchor check prints the file's SHA-256, the edition date, the parser version, and the entry counts, then each missing number with its source (`taxonomy <capability id>` or `test <test name>`), and fails if any is missing. The comparison prints each anchored or declared number whose own line changed, whose subtree changed, or that was added or removed, then the count unchanged; it fails only on a removed number. It never prints rules text or headings, only numbers, statuses, counts, digests, and dates. The drift check prints the same summary, then its counts, failures, and candidates as numbers, mechanic identifiers, rule numbers, and seed keyword names. With `GRIMOIRE_RULES_FILE` unset, all three tests report skipped, never passed. The default test run, `pnpm validate`, and CI never run them.

Run the anchor check at each re-plan checkpoint, and in each change that adds taxonomy anchors or declares new rule numbers. Run the drift check too when a new edition arrives, the seed is refreshed, or a change edits the alias table or the engine's keyword table. Record the file's SHA-256, the edition date, and the results in that change's evidence, as numbers and digests only.

## In The App

The app's Engine Coverage pages and card detail region (`docs/architecture.md`, "Catalog Routes") show the support manifest's tiers and face reasons, not the files here. A card counts as covered there exactly when the rules library's per-card decision grants it: a `current` row rated Covered or Verified, with no catalog blocker. For a current card that is not granted, its face and tier reasons become blockers: `capability:<id>` for each capability a reason names, `keyword:<name>` for a keyword the engine cannot run, `production:<id>` for `template_untested`, `characteristic:<detail>`, `catalog:<code>`, and `reason:<code>` for the rest. Capability blockers rank apart from the others, by how many of a format's current, not-granted legal cards they block. So a regenerated manifest changes what the app shows after the next start.

The server embeds `data/capability-taxonomy.json` when it is built and labels each capability blocker with its `name` and `rules` numbers. It reads each capability's `id`, `name`, `kind`, `rules`, and `present` flag, in the file's order, and no other file here. Every capability must carry a boolean `present`, or the server rejects the taxonomy. The glossary at `/glossary` uses `present` and `rules` for each mechanic's engine status: a mechanic's capabilities are the ones its keywords name in the engine's keyword table and grammar, plus those anchored on a rule in its own subtree. A taxonomy edit therefore reaches the app on the next image build (`pnpm start` rebuilds it). The page counts catalog cards by format, while this tool ranks capabilities by staples and decks; neither reads the other's output.

## What Stays Out

- **EDHREC data.** The staple-source sample is never committed. `gate` runs only on an owner-collected, ignored sample.
- **MTGJSON files.** They are never committed. Only their digests in `inputs.json` and the derived `milestone-decks.json` are.
- **The coverage report.** About 97 MB, it stays ignored under `.tmp/rules-coverage/`. Only its digest and the extracts are committed. `--json` streams it to the host file. A report too large to check as JSON in one string (about 512 MiB) is not written.
- **Narratives.** The archived `staple-coverage.md` and `deck-milestones.md` stay in the archive.

## Per-Change Evidence

Every roadmap change records these items in its design's Implementation Evidence (archived roadmap, area 15):

1. the estimated points from the roadmap;
2. the actual effort, as the points the change would be estimated at in hindsight, plus its commit count;
3. capabilities added, split, merged, or found unneeded;
4. corrections made to the staple map or the deck map;
5. staples and milestone decks unlocked, predicted against actual;
6. the effect on the performance budgets: the explicit performance command's p95 values, with machine load;
7. productions and templates added, the reviewed sample for each new production, the cards moved to Covered or Verified, and the catalog-wide diff of trees and tiers;
8. walk, AI policy, and fingerprint effects as they landed.

Progress (staples supported, the staple-curve position, milestone decks playable, and catalog cards supported) is read from the outputs here and from the coverage report, never from a hand-kept list. The order of the roadmap changes not yet proposed lives in the archived roadmap until the first re-plan checkpoint. After that, it lives in the latest checkpoint change's design. Nothing here holds it.
