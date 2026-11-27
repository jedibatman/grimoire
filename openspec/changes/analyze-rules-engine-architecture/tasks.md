Status: drafted 2026-11-25 on branch `plan/analyze-rules-engine-architecture`; plan review closed after six rounds (the last three on the owner's EDHREC revisions) with no further material feedback (design Plan Review Evidence). The owner approved the plan on 2026-11-27 (task 1.4); apply may start. Tracks A, B, and C (sections 3, 4, and 5) may run as concurrent contributors with the write scopes in design Decision 12; section 6 starts only after tasks 3.6, 4.6, and 4.7, section 7 only after task 6.7, and section 8 only after tasks 5.6 and 7.6. On 2026-11-27 the owner revised the plan to add deck-playability milestones, progress tracking, and a learning loop (design Decisions 16 and 17); that revision has its own plan review (task 7.1). The orchestrator alone edits this file, the design's evidence sections, and `analysis/README.md` and `analysis/inputs.json`, and alone commits. The change writes only its own directory, `docs/decisions/0005-rules-engine-architecture-direction.md`, and `docs/decisions/decision-index.md`. No code, test, spec, script, or manifest outside the change is edited.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate analyze-rules-engine-architecture --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`
- [x] 1.2 Run independent plan review of the proposal, the delta, the design, and this file against the rules library, the seed bundle, the `mtg-rules-capabilities` and `openspec-change-governance` main specs, decision records 0001 and 0002, and the two related changes; fix and rereview material findings until none remain; record each round, including the no-further-material-feedback closeout, in design Plan Review Evidence
- [x] 1.3 Commit the plan, signed, on `plan/analyze-rules-engine-architecture`
- [x] 1.4 Get the Repository Owner's approval of the plan and record it in design Implementation Evidence

## 2. Baseline (Orchestrator)

- [x] 2.1 Create `analysis/README.md` (the deliverable index of design Decision 1 and the refresh rule of design Decision 2) and `analysis/inputs.json` with the pinned integration-branch commit, the seed bundle's SHA-256 and manifest fields, and the library's `RulesContract` values at that commit
- [x] 2.2 Record in `analysis/README.md` the state of `surface-card-interactions` and `close-commander-playtest-gaps` (merged or not, and their branch tips) at the pinned commit

## 3. Track A: Engine Assessment (D1, Draft D2)

- [x] 3.1 Write one section of `analysis/engine-assessment.md` per topic in "Repo-grounded engine assessment", including format and variant modeling, each citing files and lines or members at the pinned commit as code-formatted paths, and confirming or correcting every lead in design Context
- [x] 3.2 Add the touch-point table and the strain ranking of design Decision 3
- [x] 3.3 Run the explicit performance command of design Decision 3 on an idle machine and record machine, runtime, repetitions, percentiles, and budget margins; add the growth projection
- [x] 3.4 Draft `analysis/capability-taxonomy.json` (D2) from the starting list in design Decision 7: IDs, definitions in Grimoire's own words, rule numbers, prerequisites, efforts on the design Decision 8 scale (each assuming its prerequisites exist), and present-today flags; record every addition, split, or removal with its reason in D1
- [x] 3.5 If a change named in task 2.2 merges before task 3.6, the orchestrator merges the integration branch into this branch, Track A re-reads the affected sections at the new commit (design Decision 2), and the orchestrator updates `analysis/inputs.json` (not triggered: `close-commander-playtest-gaps` had merged before the pin, and `surface-card-interactions` had not merged by task 3.6; the seed-refresh merge left the rules library and its tests unchanged)
- [x] 3.6 Lane R1: independent review of D1, the performance record, and draft D2 (design Decision 14); fix and rereview to closure; record in design Implementation Evidence; commit D1, draft D2, and tasks 3.1 to 3.6 together

## 4. Track C: Staple-Source Gate (D4, D6 Gate Mode)

- [x] 4.1 Owner reads Scryfall's card-object documentation in a browser (on 2026-11-27 the owner directed the agent to read it once in the in-app browser instead); record in `analysis/staple-source-validation.md` what it says `edhrec_rank` and `game_changer` mean and any stated window or source
- [x] 4.2 Write the streaming seed reader and the `gate` mode of `analysis/tools/staple-coverage.mjs` (design Decision 8); compute the universe, V1, V2, and s(I) for every color identity, and record them in D4 with the partner and background bias of V2
- [x] 4.3 Collect the EDHREC sample in the in-app browser within the limits of design Decision 5 (the four named pages, top cards, commanders, lands, and mana rocks, each read once with page-text extraction, no script, endpoint call, or response reading) into an ignored file under `.tmp/analysis/`; log each page load (URL and time) in D4; if the site blocks the agent, stop at once and have the owner finish the sample by hand, and record which route was used; record the URLs, access date, window, sample sizes, and the file's SHA-256
- [x] 4.4 Run `gate` on the sample; record recall, Spearman correlation, two-way overlap, land recall, the mana-rock and commander diagnostics, the pass or fail result per variant, the note that the cutoffs followed a preliminary look, and at most 20 named example cards
- [x] 4.5 Present every measure to the owner: on a pass, record the owner's acknowledgment and the chosen variant in D4, and the orchestrator records the variant in `analysis/inputs.json`; on a fail, record the owner's choice among the design Decision 5 options and stop section 6 until it is carried out (2026-11-27: V2 passed, V1 failed, the commander diagnostic was low; the owner chose to refresh the seed first, so no variant is accepted and section 6 waits for task 4.7)
- [x] 4.6 Lane R2, first pass on D4 and the `gate` mode: the page-load log checked against the design Decision 5 limits (only the four named pages, each once, no endpoint calls), no EDHREC data committed, statistics recomputed from the sample; fix and rereview to closure; record; commit D4, D6, and tasks 4.1 to 4.6 together
- [x] 4.7 After the seed-refresh change lands, merge it into this branch (2026-11-27: the owner approved merging branch `data/refresh-catalog-seed` directly, merge commit `3909d30e`), re-pin `analysis/inputs.json` (commit, seed digest, and manifest fields), rerun `gate` on the same ignored sample file (no page is read again), record the new measures beside the 2026-06-01 results in D4, present them to the owner, and record the owner's acknowledgment and chosen variant in D4 and `analysis/inputs.json`; Lane R2 rechecks the rerun; commit D4, `analysis/inputs.json`, and this task together

## 5. Track B: Open-Source Comparison (D3)

- [x] 5.1 Read each project's license file and record license, repository, activity, and card-count claims; settle Wagic's license from its own files
- [x] 5.2 Run the two-hour search for open-source research engines; include each one with an OSI-approved license, and list excluded ones with the reason
- [x] 5.3 Fill the comparison matrix of design Decision 4, one row per project, citing each project's own files or pages by `https:` link
- [x] 5.4 Write each project's narrative: ideas worth borrowing, ideas to avoid, and the two worked card examples, in the analysis's own words under the clean-room rules
- [x] 5.5 Add the explicit statement that no code, card script, grammar, or data file was copied, translated, or vendored and that no dependency was added
- [x] 5.6 Lane R2, pass on D3 against design Decision 4; fix and rereview to closure; record; commit D3 and tasks 5.1 to 5.6 together

## 6. Track D: Staple Coverage Ranking (D2 Final, D5, D6, D7)

- [x] 6.1 After tasks 3.6 and 4.6, generate the catalog coverage report with the four guards of design Decision 6 at the final pinned commit; the orchestrator records its SHA-256, capability version, and the two matching image IDs in `analysis/inputs.json`
- [x] 6.2 Add the `extract` mode to D6 and write `analysis/staple-support.json` for the accepted variant's 300-card staple list with its annotations
- [x] 6.3 Map every staple to its capabilities or `supported` in `analysis/staple-capability-map.json` (D5), with a note for every judgment call and no Oracle text copied
- [x] 6.4 Finalize D2: every capability a staple needs exists, prerequisites are acyclic, and efforts are set; log every change from the draft in `analysis/staple-coverage.md`
- [x] 6.5 Add the `rank` mode to D6 per design Decision 8; the orchestrator records the input digests in `analysis/inputs.json`; run it twice and record both output SHA-256 values, which must match
- [x] 6.6 Write `analysis/staple-coverage.md`: the method, the unweighted ranking, the rank-weighted and doubled-framework sensitivity runs, the coverage curve at 50, 100, and 300 staples, the support share today, the `game_changer` staples, and what a non-Commander format would need
- [x] 6.7 Lane R3: independent rerun of `rank`, digest check, review of the final D2 and its change log, and the 30-staple remap sample (design Decision 14); fix and rereview to closure; if D5 or D2 changed, the orchestrator records their new digests and `rank` is rerun twice before the commit; record; commit D2, D5, D6, D7, and tasks 6.1 to 6.7 together (closed 2026-11-27 after three rounds, on the owner's best-effort decision; design Implementation Evidence)

## 7. Track F: Deck-Playability Milestones (D10)

- [x] 7.1 Plan review of the owner's 2026-11-27 revision (design Decisions 9, 12, 13, 14, 16, and 17, the spec, the proposal, and this section); fix and rereview to closure; record in design Plan Review Evidence; get the owner's approval of the revision and record it in design Implementation Evidence; commit the revision, signed
- [ ] 7.2 Pick the four precons per design Decision 16: list candidate products from the seed, check the publisher's terms, read each needed decklist article once on `magic.wizards.com` within the page limits, and transcribe the picked decks into the ignored `.tmp/analysis/precon-sample.txt` in the design's layout; log in `analysis/deck-milestones.md` each URL and access time, the picked and skipped commanders with reasons, and the file's SHA-256; the orchestrator pins it in `analysis/inputs.json`; if the site blocks the agent, stop at once and have the owner finish by hand; on a terms bar or a shortfall, record the owner's choice
- [ ] 7.3 Add the `deck-extract` mode to D6 and write `analysis/milestone-decks.json` and `analysis/deck-support.json` with the design's name resolution; the orchestrator records their digests in `analysis/inputs.json`
- [ ] 7.4 Map every deck card that is neither in D5 nor supported today in `analysis/deck-capability-map.json` in D5's canonical form, with a note for every judgment call and no Oracle text; log in `analysis/deck-milestones.md` every D2 edit; after any D2 edit, the orchestrator re-pins D2, `rank` is rerun twice, and `analysis/staple-coverage.json` and `analysis/staple-coverage.md` are regenerated and updated; the orchestrator records the new digests
- [ ] 7.5 Add the `deck` mode to D6 per design Decision 16; run it twice and record both output SHA-256 values, which must match; write `analysis/deck-milestones.md` with the method, per-deck status today, the staple order and the deck-first order with each deck's completing step and points, the cards left to author, and the staple curve under both orders
- [ ] 7.6 Lane R3, deck pass, and lane R2 on the precon page-load log and D10's EDHREC and terms handling (design Decision 14); fix and rereview to closure; record in design Implementation Evidence; commit D10, the D6 deck modes, any D2 and D7 changes, `analysis/inputs.json`, and tasks 7.2 to 7.6 together

## 8. Track E: Target Architecture And Decision Record (D8, D9)

- [ ] 8.1 Write `analysis/target-architecture.md` (D8): each area of design Decision 9 with current state, options, recommendation, cost, staples unlocked, risks, and invariant check; the fit of design Decision 10; and the ordered roadmap with every field design Decision 9 lists, grouped into the deck milestones of D10, with the staple order and the deck-first order both presented for the owner's pick, placed by its sequencing rule, with a reason wherever the order differs from D7 and the stated trade wherever a capability moves earlier to finish a deck; and area 15, progress tracking and the learning loop, under the rules of design Decision 17
- [ ] 8.2 Draft decision record 0005 as `analysis/decision-record-draft.md` per design Decision 11
- [ ] 8.3 Lane R4: independent broad review of D8 and the draft against D1, D3, D7, D10, and the library's invariants; fix and rereview to closure; record
- [ ] 8.4 Get the owner's acceptance of D8 and the draft. On a rejection, record it and its reason in the draft and let the owner choose: revise (back to task 8.1, then task 8.3 again) or archive as-is; for archive as-is, commit D8, the draft, and tasks 8.1 to 8.4 together and skip task 8.5
- [ ] 8.5 Write `docs/decisions/0005-rules-engine-architecture-direction.md` from the accepted draft with `Status: Accepted` and `Current state: Not current`, and add its row to `docs/decisions/decision-index.md`; run `pnpm run check:docs` and `pnpm check:naming`; commit D8, D9, and tasks 8.1 to 8.5 together

## 9. Closeout And Archive (Orchestrator)

- [ ] 9.1 Lane R2, final pass: check the full diff against `$(git merge-base main HEAD)` for the allowed write scope, absolute local paths, rules-like text, Oracle text or article prose in D10, and any manifest, lockfile, project, or submodule change
- [ ] 9.2 Run `pnpm exec openspec validate analyze-rules-engine-architecture --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`; record results
- [ ] 9.3 Archive with `pnpm exec openspec archive analyze-rules-engine-architecture --skip-specs`; in the same signed commit, add the archived `analysis/target-architecture.md` link to decision record 0005's `Related` list (if task 8.5 ran) and rerun the four checks
- [ ] 9.4 Hand the roadmap to the owner: list each follow-up change in order so each can be proposed on its own
