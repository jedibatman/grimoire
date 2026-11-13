## 1. Plan Approval And Program Alignment

- [x] 1.1 Strictly validate the proposal, design, `current-state-documentation` delta, and this task graph. Confirm the normal-sync archive mode, that no `openspec-change-governance` delta is needed (design Decision 9), and that each owner decision on OD-1 to OD-6 (2026-11-13) is reflected where the design marks it.
- [x] 1.2 Obtain independent plan review in two lanes: (a) OpenSpec semantics and fidelity to the umbrella `current-state-documentation` handoff, Task 3.5 wording, and the legacy disposition table; (b) documentation authority, checker rule precision, and coordination with `establish-dotnet-identity`. Fix material findings, rereview until no material feedback remains, and record each lane under "Plan Review Evidence".
- [x] 1.3 Record the Repository Owner's answers to OD-1 to OD-6. Where an answer differs from the default, revise the affected decision, delta, and tasks, and rerun Task 1.2's review for the change. The 2026-11-13 answers are in the design's Open Decisions table; OD-6 changed, so its revision needs that rereview.
- [x] 1.4 Check umbrella Task 3.5 and add the design Decision 13 coordination clause to umbrella Task 8.4. Commit the apply-ready change, its plan-review evidence, and both umbrella edits together.

## 2. Documentation Quality Checker

- [x] 2.1 Add the authorized one-word `export` to `enumerateGitCandidates` in `scripts/check_openspec_governance.mjs`. Change nothing else, and prove `pnpm run test:openspec-governance` passes unchanged.
- [x] 2.2 Implement `scripts/check_docs.mjs` per design Decision 8:
  - reuse `enumerateGitCandidates` and `CANONICAL_LEGACY_ENTRIES`;
  - apply the links-and-anchors, unique-heading, unique-basename-and-ExDoc-extras, repository-path, command, retired-corpus, decision-record, machine-local-path, and secret-grammar rules;
  - accept the listed pnpm and Mix built-ins;
  - support `--paths <prefix>...`;
  - produce repository-relative, value-masked diagnostics, with no network access and no new dependencies.
- [x] 2.3 Implement `scripts/check_docs.test.mjs` with Node's test runner in temporary directories. Cover one positive and one negative case per rule, plus these named cases:
  - **Links and headings:** a link to an archived change; a GitHub slug with a duplicate suffix; a duplicate heading in one file; a link-shaped template such as `[NNNN](NNNN-....md)` inside a fenced code block and inside an inline code span, both not flagged; a link from a current doc to an archived change's `README.md` fails because it shares the `README.md` basename with a current doc.
  - **Commands:** an unknown `mix` task; a `mix.exs` alias; a `pnpm --filter` script.
  - **Paths and placeholders:** placeholder and `docs/0` name/arity skipping; a path that exists only as an ignored file and still fails.
  - **Retired corpus:** "post-M002" matched; the prose phrase "owner plan" not matched; legacy paths skipped only while present.
  - **Decision records:** a superseded record with a broken successor link; links to a main spec, an archived change under `openspec/changes/archive/**`, another record, the decision index, an in-file `#anchor` that matches a heading, and an external `https:` URL all pass; an in-file `#anchor` with no matching heading fails; links to an active change, `README.md`, a guide, and a script each fail.
  - **Basenames and extras:** two current docs sharing a basename; a current doc missing from `mix.exs` extras; an extras entry naming a missing file.
  - **Secret grammar, not flagged:** `"tokenCount": 0`, `"oauth_tokens": 2`, and `"secretBearingRecordFamilyCountCompared": 5`; the `postgres` default in `Password=postgres` and `ecto://postgres:postgres@host`; the dotted name `Grimoire.Server.Features` (not a JWT).
  - **Secret grammar, flagged:**
    - non-placeholder string values under camelCase, PascalCase, and sectioned keys: `ClientSecret`, `accessToken`, `refreshToken`, `dbPassword`, `apiKey`, `Section__ClientSecret`, and `Target__Identity__ClientSecret`;
    - a shell default expression for a password-named variable with a non-placeholder default;
    - a non-default URL credential;
    - a quoted client-secret value;
    - a short-value boundary;
    - a runtime-built JWT;
    - a masked diagnostic.
  - **Machine-local paths:** a `file://` URL flagged.

  Build every token-shaped fixture (GitHub and AWS prefixes, PEM headers, JWTs) at runtime from fragments so no literal reaches the source file.
- [x] 2.4 Add `check:docs` and `test:docs` to the root `package.json` scripts only. Prove `pnpm install --frozen-lockfile --ignore-scripts` leaves the lockfile unchanged.
- [x] 2.5 Run `pnpm run test:docs`. Run `pnpm run check:docs` on the current tree and record its violations in the design as the curation worklist. Do not wire CI yet.
- [x] 2.6 Obtain independent checker review covering rule precision, false-positive and false-negative risk, and the export-only governance edit. Fix and rereview material findings, run strict validation and `pnpm run check:openspec`, record "Slice 2 Implementation Review Evidence", update Tasks 2.1-2.5, and commit the slice.

## 3. Decision Records

- [x] 3.1 Create `docs/decisions/decision-index.md` stating the record format, `Status` versus `Current state` semantics, supersession rules, the rationale-only boundary, and the link rule from design Decision 8: among repository files, records link only main specs (`openspec/specs/**`), archived changes (`openspec/changes/archive/**`), other records, and this index; in-file `#anchor` links and external `https:` links are allowed. Include an index of every record.
- [x] 3.2 Create records 0001 (Scryfall-current catalog source and reassessment trigger) and 0002 (rules provenance without verbatim text), both `Accepted` / `Current`, from the legacy sections named in design Decision 7. Link the named main-spec requirements and present the provider-role split as not implemented.
- [x] 3.3 Create records 0003 (Vue 3 target frontend) and 0004 (.NET 11 feature-first modular monolith with the EF Core/Npgsql 10.x exception), both `Accepted` / `Not current`. Inline their rationale, link only the `bootstrap-dotnet-platform` archive and the synced target specs, and name `cut-over-and-retire-phoenix` in plain text under "Becomes Current When".
- [x] 3.4 Add Fact Verification Evidence rows for each record's factual claims, such as dates, vote results, and spec requirement names.
- [x] 3.5 Obtain independent review of rationale fidelity to the legacy and umbrella sources and of accepted-but-not-current accuracy. Fix and rereview material findings. Confirm `pnpm run check:docs --paths docs/decisions/` reports nothing, then run strict validation and `pnpm run check:openspec`. Record "Slice 3 Implementation Review Evidence", update Tasks 3.1-3.4, and commit the slice.

## 4. Development And Operations Guides

- [x] 4.0 Tell the identity lane that the tracked window from design Decision 10 is open on the shared branch (`main` as advanced by the orchestrator). For every README or architecture section that this slice copies, record its source commit and heading in the Slice 4 evidence.
- [x] 4.1 Create `docs/development/target-development.md` from the README target sections: prerequisites, Compose loop, guards and overrides, native loop, connecting a legacy catalog, validation, and contract regeneration. Check every command, port, variable, and script behavior against `package.json`, `scripts/target/stack.mjs`, `compose.target.yml`, and `src/backend/Grimoire.Server/Properties/launchSettings.json`. Refer to the `GRIMOIRE_TARGET_*_PASSWORD` variables and `compose.target.yml` for local default passwords instead of quoting the `*_local_only` values.
- [x] 4.2 Create `docs/operations/target-operations.md` with catalog health states, readiness reason codes, diagnostics and event IDs, reset and rollback, and `## Local Security Boundary` (loopback-only target ports). Check against the target source, the delivery spec, `compose.target.yml`, and the stack script.
- [x] 4.3 Create `docs/development/phoenix-development.md` covering:
  - Compose and native loops, and the Keycloak sidecar;
  - catalog bootstrap, sync, and seed commands, pointing to `src/priv/catalog/mtg/default_cards_seed_manifest.json` and `mix catalog.seed.refresh mtg` instead of counts;
  - the Scryfall cache facts from design Decision 12, in neutral wording: the cache is not authoritative, is refilled on demand from Scryfall's current bulk file, and is not needed for bootstrap or recovery;
  - database bootstrap and seeded defaults;
  - `mix grimoire.playtest.coverage`;
  - the quality gates and the Playwright browser suite.

  Check against `mix.exs`, `src/lib/mix/tasks/**`, `src/config/**`, `docker-compose.yml`, and `package.json`.
- [x] 4.4 Create `docs/operations/phoenix-operations.md` covering:
  - admin bootstrap and recovery tasks;
  - catalog and pricing operations, with cadences from `src/config/config.exs`;
  - the `/admin` and `/admin/jobs/:id` operator controls;
  - `mix collection.export`;
  - the OIDC signing-key audit and rotation runbook moved from the README;
  - `## Local Security Boundary`, verified against `docker-compose.yml`.
- [x] 4.5 Add Fact Verification Evidence rows for every retained fact group in Tasks 4.1-4.4. Drop any fact that cannot be verified.
- [x] 4.6 Obtain independent review covering fact accuracy against the source (sampling the evidence table), single-stack scoping, and no plan vocabulary or dated counts. Fix and rereview material findings. Before committing, diff each copied section from its recorded source commit to `HEAD` and recopy any change. Confirm `pnpm run check:docs --paths docs/development/ docs/operations/` reports nothing, then run strict validation, `pnpm run check:openspec`, and `git diff --check`. Record "Slice 4 Implementation Review Evidence", update Tasks 4.1-4.5, and commit the slice.

## 5. Entry Documents, AGENTS, And CI Wiring

- [x] 5.1 Diff `README.md`, `docs/architecture.md`, and `AGENTS.md` from the earliest source commit recorded in the Slice 4 evidence to `HEAD`. Carry every intervening edit into its new home, unchanged in substance, before restructuring, including edits to the architecture target sections. Carry-forward edits may land in `docs/development/**` and `docs/operations/**` (design Decision 13), never inside an identity-owned `## Target Identity …` section. Before any Slice 5 edit, capture the `mix docs` baseline set defined in design Decision 11 at the Slice 5 starting commit (run here, or in a temporary worktree at that `HEAD` if edits have begun), and record that commit with the set. Repeat the diff after every rebase onto the shared branch until this slice commits. When a rebase moves a section, re-apply its hunks in the section's new home per the restructure map; dropping one counts as reverting the identity lane. Tell the identity lane when the tracked window closes, which is when the Slice 5 commit is present on the shared branch (`main` as advanced by the orchestrator).
- [x] 5.2 Rewrite `README.md` to the fixed outline in design Decision 2:
  - `## Status` with the local-only statement, and `## Stacks`;
  - `## Quick Start` with `### Phoenix Reference Quick Start` and `### Target Quick Start`;
  - `## Identity` with `### Phoenix Reference Identity` and `### Target Identity`;
  - `## Documentation`: the authority map plus the post-baseline conflict rule;
  - `## Known Gaps`, as present-tense absences.

  Replace the roadmap link with decision record 0001 and the stale "current slice" pointer with an umbrella link.
- [x] 5.3 Restructure `docs/architecture.md` to exactly the outline pinned in design Decision 3, following the restructure map. Each capability in `### Phoenix Capabilities` gets a summary and a spec link. Remove seed counts, "post-M002", the Deferred Work list, and the roadmap link. Carry any target identity text already landed by `establish-dotnet-identity` into `### Target Identity`, unchanged in substance.
- [x] 5.4 Edit `AGENTS.md`:
  - OpenSpec Governance: add the post-baseline conflict rule and an authority-map pointer, and replace the manifest-path sentence with the interim wording from design Decision 9.
  - Documentation Expectations: extend the README/architecture update rule as described in design Decision 10.
  - Point the Target Stack Rules reference to "umbrella register row G12" at decision record 0004.
- [x] 5.5 Apply the authorized explicit-list `mix.exs` `docs/0` extras edit from design Decision 11. Apply the gate in design Decision 11:
  - use the baseline set captured in Task 5.1 at the Slice 5 starting commit: ExDoc `documentation references …` warnings printed after `Generating docs...`, de-duplicated by message plus source file;
  - after the edit, run `MIX_ENV=dev mix compile`, then `MIX_ENV=dev mix docs`, and record the post-change set with the same definition;
  - accept only post-change records in the recorded exception categories, and note each accepted record's category; compile warnings are out of scope;
  - confirm the missing-roadmap record is gone;
  - confirm `readme.html` is still the main page, with one page per listed file;
  - inspect the generated HTML to confirm that `README.md`, guide, and decision-index links resolve to their intended pages.
- [x] 5.6 Add Fact Verification Evidence rows for the retained README and architecture facts, then run `pnpm run check:docs` on the whole tree until it passes with no exceptions.
- [x] 5.7 Add the `Test documentation checks` and `Check documentation` steps to the `openspec-governance` CI job and rename its display name to "OpenSpec governance and docs" without changing the job ID. Verify the workflow still parses. Tell the identity lane that `check:docs` now gates its docs and OpenSpec files (design Decision 10).
- [x] 5.8 Obtain independent review covering:
  - honest per-stack status;
  - authority-map completeness;
  - restructure-map coverage of every former section;
  - the pinned outlines and unique headings;
  - identity-home and shared-spot fitness for `establish-dotnet-identity`;
  - no lost verified fact.

  Fix and rereview material findings. Run `pnpm run test:docs`, `pnpm run check:docs`, `pnpm run check:openspec`, strict validation, `mix precommit`, and `git diff --check`. Record "Slice 5 Implementation Review Evidence", update Tasks 5.1-5.7, and commit the slice.

## 6. Isolated Legacy Retirement And Zero-Exception Switch

- [x] 6.1 Before deleting anything, rerun the inbound-reference scan from the design Validation Plan (including the `scripts/check_docs*.mjs` exclusion) and confirm the only remaining references are in the allowed history, governance, and checker locations.
- [x] 6.2 Stage the retirement:
  - `git rm` the eight canonical legacy files and `openspec/legacy-planning-manifest.sha256`;
  - change the `AGENTS.md` legacy sentence to its final form from design Decision 9;
  - update this slice's checkboxes and evidence.

  Stage nothing else. Do not commit yet.
- [x] 6.3 Prove zero-exception mode on the staged tree:
  1. Confirm the on-disk `docs/planning` directory is absent. If ignored files keep it alive, list them. Remove only operating-system metadata files such as `.DS_Store` or `Thumbs.db`, and stop and ask the Repository Owner about anything else.
  2. Run `pnpm run test:openspec-governance` and `pnpm run check:openspec`; both must pass with the manifest absent.
  3. In a temporary copy of the repository, recreate an empty `docs/planning` directory and confirm `check:openspec` fails. Do not keep the probe.
- [x] 6.4 On the staged tree, rerun the inbound-reference and runtime-reference scans (both empty), `pnpm run check:docs`, strict validation, and `mix precommit`. Record the results under "Slice 6 Implementation Review Evidence".
- [x] 6.5 Obtain independent review of the exact staged diff: deletions plus one sentence and this change's evidence only, byte-exact canonical paths, no remaining reference, and governance mode switched. Fix and rereview material findings, then commit the isolated retirement.

## 7. Host-Local Pruning, Integrated Evidence, And Archive

- [x] 7.1 Before any deletion, prove regenerability for each design Decision 12 item and record it under "Host-Local Pruning Evidence". Name each item by repository-relative path, configuration variable, or Docker name, never by a machine-local absolute path, and record its size. Use read-only commands only. Never stop, restart, or quit Docker Desktop.
  - **Scryfall bulk cache** (`GRIMOIRE_CATALOG_CACHE_DIR`):
    - list every cache location found: the Compose bind-mount source, any native `GRIMOIRE_CATALOG_CACHE_DIR` value or its default, and the ignored repository-local `/.catalog-cache/`; record each size and say which one is the roughly 4 GB item;
    - cite `Grimoire.Catalog.Scryfall.fetch_bulk_dataset!/1` and `ensure_bulk_file!/1` in `src/lib/grimoire/catalog/scryfall.ex`, and the consumers that reach them: `mix catalog.sync`, `mix catalog.seed.refresh mtg`, and the `@daily` pricing refresh (`run_pricing_refresh/4`, around `src/lib/grimoire/catalog.ex` lines 2417-2427, scheduled in `src/config/config.exs`);
    - confirm `mix catalog.bootstrap` loads the committed seed without the cache;
    - search `src/lib/`, `src/config/`, `src/test/`, `tests/`, `e2e/`, `src/priv/catalog/`, the Compose files, `scripts/`, and the current docs, and confirm no test, fixture, seed, or doc needs a specific cached snapshot file (the seed manifest's `source_download_uri` is provenance only);
    - state the trade-off: only Scryfall's current bulk file can be downloaded again; the past daily snapshots in the cache cannot, and the owner accepted that loss.
  - **Retired recognition artifacts:** list the ignored paths. Confirm that no current code, configuration, Compose file, script, test, or doc references them. Record that the recognition work was retired in commit `8f4e243` and has no consumer, so nothing needs regenerating; if any consumer is found, the item fails proof.
  - **Orphan recognition volume:** record its exact name and size. Confirm it is empty (`docker system df -v`), that `docker ps -a --filter volume=<exact-name>` lists no container, and that no Compose file in the repository names it.
  - Any item without proof is marked "kept" with the reason and reported to the owner. It is not deleted.
- [x] 7.2 Approval-gated deletion. The orchestrator shows the owner the proven items with their exact paths, the exact volume name, and the sizes, and states for each item whether it is regenerable (the cache) or lost for good (past Scryfall snapshots and the recognition artifacts). It also tells the owner that the next daily pricing run will download one current bulk file again, so part of the freed space is temporary. Then it asks for an explicit yes on that list. The plan's approval does not count as that yes. With a yes:
  - immediately before deleting, run the in-use check: no running Phoenix process, native or container; no catalog or pricing refresh job executing; no `*.part` file in the cache; and no running container bind-mounting the cache. If any check fails, keep that item and report it to the owner;
  - delete only the approved items that passed the in-use check: the listed directories by exact path, with no wildcards;
  - remove the volume with `docker volume rm <exact-name>` only after rechecking that no container uses it;
  - never use `docker system prune`, `docker volume prune`, or any bulk or wildcard delete, and never stop, restart, or quit Docker Desktop;
  - read back: each deleted path is absent, the volume is absent from `docker volume ls`, and every unproven or unapproved item is still present;
  - record the approval date, the outcome per item, and the space freed in "Host-Local Pruning Evidence".

  Without a yes, nothing is deleted, and the evidence records the items as kept.
- [x] 7.3 On the final tree, run `pnpm run test:docs`, `pnpm run check:docs`, `pnpm run test:openspec-governance`, `pnpm run check:openspec`, strict validation of every active change and main spec, `MIX_ENV=dev mix compile` followed by `MIX_ENV=dev mix docs` scored with the Decision 11 gate, `mix precommit`, `git diff --check`, and the hygiene scans, and record the exact results.
- [x] 7.4 Obtain independent broad implementation and evidence review against every `current-state-documentation` requirement and scenario, the umbrella handoff, and the legacy disposition table. Fix and rereview material findings until no material feedback remains, and record "Integrated Implementation Review Evidence".
- [x] 7.5 Record the integrated evidence and accepted limitations, including the pending first GitHub Actions run after the owner pushes and the host-local pruning outcome. Mark all tasks complete and commit the archive-ready change.
- [ ] 7.6 Verify the implementation against every added requirement and scenario, then archive with normal spec sync to create `openspec/specs/current-state-documentation/spec.md`. Validate all remaining active changes and main specs strictly, run `pnpm run check:openspec` and `pnpm run check:docs`, and check umbrella Task 3.6. Commit the archive move, the synced main spec, and the umbrella checkbox together.
