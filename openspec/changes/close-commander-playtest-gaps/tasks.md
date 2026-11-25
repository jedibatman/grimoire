## 1. Plan Approval

- [x] 1.1 Strictly validate the proposal, design, three deltas, and tasks: `pnpm exec openspec validate close-commander-playtest-gaps --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`.

  Evidence (2026-11-25): strict validation, `check:openspec`, `check:docs`, `check:naming`, and `git diff --check` pass.
- [x] 1.2 Complete independent plan review until no material feedback remains, and record each round in the design's Plan Review Evidence. Commit the approved plan.

  Evidence (2026-11-25): plan review closed at Round 2 with no further material feedback (design, Plan Review Evidence).

## 2. Rules Library Commander Choice

- [ ] 2.1 Add `CommanderZoneChoice` and `CommanderState.ZoneChoices`; move lethal commanders to the graveyard and record the choice; add `choose_commander_zone` legal actions, its transition, the two error codes, the priority gate, and the loss cleanup; bump the engine version (design D-1).
- [ ] 2.2 Update and add the rules-library tests, the public surface, and the version pins (design D-8).

## 3. AI Policy

- [ ] 3.1 Add the command-zone, attack, block, and combat-damage decisions to `OpponentPolicy`, bump the AI policy version, and add v2 to the diagnostics allow-list (design D-2 to D-5).
- [ ] 3.2 Add the policy tests; update the HTTP command tests and version pins; regenerate and review the seeded walks and add the fixture-wide combat check (design D-5, D-8).

## 4. Browser And Transport

- [ ] 4.1 Map `objectIds` to `object_ids`, document it, and regenerate the application OpenAPI document and browser types (design D-7).
- [ ] 4.2 Add the `cards` control, its count check, and the `choose_commander_zone` labels; add the pre-sign-out hook and the playtest page's task (design D-6, D-7).
- [ ] 4.3 Add the Vitest and browser tests, and update `README.md` and `docs/architecture.md` (design D-8).

## 5. Validation, Review, And Closeout

- [ ] 5.1 Run `pnpm validate`, `pnpm check:naming`, and the playtest resource suite (`scripts/perf/playtest`, since the AI now evaluates combat), and record the results in the design's Verification Evidence.
- [ ] 5.2 Complete independent implementation and evidence review until no material findings remain, and record each round in the design's Implementation Review Evidence.
- [ ] 5.3 Commit the implementation with its task state and evidence, then archive the change with normal spec sync.
