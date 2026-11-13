## Why

Grimoire's current documentation still mixes three kinds of truth. `README.md` (712 lines) and `docs/architecture.md` (462 lines) describe the frozen Phoenix reference, the .NET/Vue bootstrap, local commands, operator procedures, and future direction in one stream, and they already drift: the README names the archived `bootstrap-dotnet-platform` as "the current slice", links a roadmap the program is retiring, records dated June 2026 seed counts and bulk-file sizes as if they were current, and repeats "post-M002" plan vocabulary. Beside them sits a frozen legacy corpus of 7,609 Markdown lines (`docs/planning/**` and `docs/catalog-source-roadmap.md`) plus one raw browser artifact that governance allows only to be deleted. The eight baseline capabilities that verified its facts were synced on 2026-07-20, so the corpus can now be retired and the current docs made trustworthy.

## What Changes

- Add the `current-state-documentation` capability: one explicit authority map, honest per-stack status, accepted-but-not-current decision records, relevance-based history, a post-baseline rule that specs and generated contracts win over prose, and continuous documentation checks.
- Restructure current docs around that map: a concise `README.md` (status, quick start, authority map, known gaps); `docs/architecture.md` for implemented architecture and local topology, labelled per stack; per-stack guides under `docs/development/` and `docs/operations/`; and decision records under `docs/decisions/`.
- Add four accepted decision records: the Scryfall-current catalog source and its reassessment trigger, rules and banlist provenance without verbatim redistribution, the Vue 3 target frontend, and the .NET 11 feature-first modular monolith. The last two are explicitly accepted but not current until cutover.
- Move every verified fact a current reader needs out of the legacy corpus and the oversized README into its home. Each retained fact is checked against code, configuration, tests, or a synced main spec, and unverifiable claims are dropped. Plan ledgers, milestone status, review logs, and dated counts are dropped; Git and OpenSpec archives keep that history.
- Add `pnpm run check:docs` with tests and wire it into the existing CI governance job. It runs offline and checks relative links and anchors, unique headings, unique basenames and the ExDoc extras list, repository paths, `pnpm`/`mix` command names, machine-local paths, secret-like material, references to the retired corpus, and decision-record metadata.
- **BREAKING** Delete the eight-file legacy corpus and `openspec/legacy-planning-manifest.sha256` in one isolated commit. Removing the manifest switches the existing governance checker to its permanent zero-exception mode in that same commit; `AGENTS.md` stops naming the manifest earlier, in Slice 5, using interim wording; the retirement commit only finalizes that one sentence.
- Give target identity documentation fixed homes so `establish-dotnet-identity` can fill them without another restructure. This change does not write target identity content that does not exist yet.

## Capabilities

### New Capabilities

- `current-state-documentation`: Documentation authority, honest implemented-state and local-topology status, accepted-but-not-current decision records, relevance-based history, the post-baseline normative conflict rule, and continuous path, link, heading, basename and extras, command, secret, legacy-reference, and decision-record checks.

### Modified Capabilities

<!-- None. `openspec-change-governance` already requires permanent zero-exception
     enforcement once the manifest is removed ("Documentation curation removes the
     manifest"), and the existing checker implements it. This change triggers that
     mode by deleting the corpus and manifest; it does not change governance
     requirements, the compiled baseline, or `check:openspec`. -->

## Impact

- Documentation: `README.md`, `docs/architecture.md`, new `docs/development/**`, `docs/operations/**`, and `docs/decisions/**`; the governance and documentation sections of `AGENTS.md`.
- Deleted: `docs/catalog-source-roadmap.md`, all six files under `docs/planning/**` (and the root itself), `.artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json`, and `openspec/legacy-planning-manifest.sha256`.
- Tooling and CI: new `scripts/check_docs.mjs` and `scripts/check_docs.test.mjs`; `check:docs` and `test:docs` scripts in `package.json` (no new dependencies); two steps added to the existing `openspec-governance` job in `.github/workflows/ci.yml`.
- Phoenix: one explicitly authorized legacy edit. The ExDoc `extras` in `mix.exs` become an explicit list of files with unique basenames, so `mix docs` resolves links to the new guides correctly and keeps `readme` as the main page (Open Decision OD-5). No Phoenix runtime, route, schema, or test changes.
- Governance checker: one authorized one-word edit, exporting `enumerateGitCandidates` so `check:docs` reuses the same file universe. No logic change, and the governance tests are unchanged.
- Target: no .NET, Vue, Compose, image, or database changes.
- Coordination: `establish-dotnet-identity` keeps its README and architecture update duty and writes into the pre-agreed target identity sections. `cut-over-and-retire-phoenix` later modifies `current-state-documentation` to flip stack status and decision-record current state.
- Local-only scope: nothing is deployed.
- Host-local data (Open Decision OD-6, owner decided 2026-11-13): three items outside Git (the Scryfall bulk cache, the retired recognition artifacts, and one orphan recognition Docker volume) may be pruned. Each needs repository proof that it can be regenerated or has no consumer, plus the owner's explicit yes on the exact list. Unprovable items are kept. Past Scryfall daily snapshots can't be downloaded again; the owner accepted that loss.
