# Milestone 5: Native macOS Runner And Integration

## Goal
Package the learned recognizer into a native macOS serving path, wire it behind the existing Elixir compatibility shell, and preserve a safe fallback to the current Rust control runner during rollout.

## Execution State
- `status`: planned
- `gate_status`: not_started
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: Milestone 4 is not complete
- `next_checkpoint`: wait for a calibrated learned recognizer before packaging or rollout work begins
- `progress_note`: The compatibility shell and durable `compare` mode are already locked, but native runner work should stay downstream of the learned recognition milestones rather than dragging serving concerns into model definition.

## Exit Gate
This milestone is complete when all of the following are true:

- the learned runner passes the seeded native-runtime gates on the current local development machine:
  - end-to-end p50 <= `350 ms`
  - end-to-end p95 <= `700 ms`
  - peak RSS <= `2.5 GB`
- `GRIMOIRE_RECOGNITION_COMMAND` can target the learned runner without Elixir-side behavior changes
- the stable `recognizer health` and `recognizer recognize` CLI contract is preserved
- Docker and Linux remain on the current matcher until a supported learned fallback exists there

## Dependencies
- Milestone 0 has fixed the compatibility shell and runtime contract.
- Milestone 2 has produced a promotable anatomy-first identity layer.
- Milestone 3 has added the scene and photo handling path that feeds the identity layer.
- Milestone 4 has frozen calibration, fusion, and rejection behavior.

## In-Scope Work
- Export the trained model to Core ML and package the runtime bundle.
- Implement the learned Swift CLI runner for health and recognize.
- Add config-only integration so the Elixir boundary can target legacy, learned, or compare mode.
- Keep `compare` available after rollout as a durable operator mode for future
  parity checks and model promotion work.
- Document and test the rollout sequence, rollback path, and platform split.

## Explicit Non-Goals
- Do not change the public recognition result envelope.
- Do not change the browser trust boundary or the explicit print-confirmation flow.
- Do not remove the Rust control runner before the learned runner has proven parity.
- Do not add new routes or auth behavior for recognition.

## Preserved Product And Runtime Invariants
- The authenticated browser flow still stages a photo, recognizes explicitly, and ends at explicit Oracle-card confirmation.
- `GET /api/health/recognition` remains the additive operator probe and stays redacted.
- The Elixir request/result boundary remains the compatibility shell around the runtime.
- The Rust matcher remains the control implementation for Docker and Linux during migration.

## Slice Breakdown

### Slice 5.1: Core ML Export And Bundle Packaging
- `subagent-friendly: yes`
- Prerequisites: a promotable model checkpoint and frozen calibration artifact exist.
- Owned scope: export pipeline, bundle layout, versioning, and validation rules.
- Required inputs: model checkpoint, calibration artifact, label vocabulary, layout-family map, and Oracle index.
- Required outputs: versioned bundle containing `model.mlpackage`, `oracle-index/`, `calibration.json`, `label-vocab.json`, `layout-family-map.json`, and `runtime-config.json`.
- Merge point: lead integrator approves the exact bundle layout before the Swift runner consumes it.
- Validation responsibility: the lead integrator verifies bundle completeness and version metadata.

#### Tasks
- Define the bundle layout and validation steps for exported learned artifacts.
- Define how model version, calibration version, and label vocabulary version are recorded.
- Define the environment variables and file paths the runner expects at startup.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: core-ml-bundle-layout-and-validation-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: final bundle layout, version naming, and runtime startup contract`

### Slice 5.2: Swift Runner
- `subagent-friendly: yes`
- Prerequisites: bundle layout and runtime contract are frozen.
- Owned scope: native CLI implementation, health command, recognize command, and additive diagnostics.
- Required inputs: the versioned bundle, JSON stdin request, OCR mode config, and max-long-edge config.
- Required outputs: stable JSON stdout for health and recognize, plus bounded stderr errors when startup or runtime fails.
- Merge point: lead integrator reconciles the runner output against the Elixir result-normalization rules.
- Validation responsibility: the lead integrator confirms command behavior stays compatible with the current CLI shape.

#### Tasks
- Define Swift CLI contract compliance for `health` and `recognize`.
- Define how the runner loads the Core ML package, OCR, and local Oracle index.
- Define additive diagnostics fields such as `runtime`, `model_version`, `layout_family`, `top_candidates`, `ocr`, `quality`, and `timings_ms`.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: swift-runner-cli-contract`
- `parallel_with_siblings: yes`
- `centralized_with_lead: stdout and stderr contract compatibility with Elixir result normalization`

### Slice 5.3: Elixir Integration And Compare Mode
- `subagent-friendly: no`
- Prerequisites: the learned runner passes basic native validation.
- Owned scope: config wiring, mode selection, compare-mode semantics, and response normalization.
- Required inputs: runner command, bundle location, and legacy control output.
- Required outputs: config support for `legacy`, `learned`, and `compare`; stable runtime-option handling; and bounded compare summaries.
- Merge point: lead integrator signs off on mode semantics and fallback behavior.
- Validation responsibility: the lead integrator ensures no user-visible behavior changes in browser or API flows.

#### Tasks
- Define `compare` mode diff reporting between learned and legacy runners.
- Define how the Elixir boundary chooses the active runner without changing request or response semantics.
- Define fallback behavior when the learned runner is unavailable on unsupported platforms.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: no`
- `expected_handoff_artifact: elixir-integration-and-compare-mode-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: runtime mode semantics, fallback rules, and user-visible contract preservation`

### Slice 5.4: CI And Rollout
- `subagent-friendly: yes`
- Prerequisites: bundle validation and compare mode are defined.
- Owned scope: CI jobs, platform-specific rollout order, smoke checks, and fallback policy.
- Required inputs: native runner, control runner, bundle artifacts, and existing smoke suites.
- Required outputs: updated CI matrix, macOS validation job, and rollout checklist.
- Merge point: lead integrator approves the rollout sequence and explicit rollback steps.
- Validation responsibility: the lead integrator confirms Docker and Linux remain protected by the legacy path until later support exists.

#### Tasks
- Define macOS-only adoption for the learned runner and Docker/Linux fallback to the current matcher.
- Define CI coverage for bundle validation, native smoke, and current browser proof.
- Define the rollback path that returns `GRIMOIRE_RECOGNITION_COMMAND` to the control runner without changing the app.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: CI-and-rollout-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: rollout sequencing, platform split, and rollback policy`

## Acceptance Criteria
- The learned runner can be targeted through the existing Elixir seam without changing the visible browser flow.
- The bundle format is versioned, validated, and reproducible.
- The current Rust matcher remains available as the fallback path.
- The compare mode produces bounded diff summaries without affecting normal operation.
- The compare mode remains available after initial rollout and does not expire
  when learned mode becomes the default on supported macOS environments.

## Test And Evaluation Requirements
- Verify the native runner preserves the stable `recognizer health` and `recognizer recognize` contract.
- Verify the bundle loads correctly on the target macOS machine.
- Verify latencies and peak memory on the Apple M4 Pro with 48 GB RAM using the seeded protocol:
  - warm up for 20 runs
  - report over the next 200 runs
- Verify browser and API behavior still end at explicit Oracle-card confirmation and do not auto-save.

## Rollback Or Fallback Plan
- If bundle validation fails, keep the current matcher and do not promote the learned bundle.
- If the Swift runner violates contract semantics, route back to the legacy runner and log the compare failure.
- If CI becomes unstable, keep the learned runner out of Docker and Linux until a supported fallback is available.

## Risks And Stop-And-Replan Triggers
- Core ML export failure is a stop condition if it cannot be corrected without changing the public contract.
- Native macOS latency or memory above the gate is a stop condition until the model or bundle is revised.
- Any change that would alter browser trust boundaries or auto-save behavior is a stop condition.

## Parallelization Plan
- Bundle packaging and Swift runner planning can proceed in parallel once the export contract is frozen.
- Elixir integration and CI planning can proceed in parallel after the native contract is stable.
- Final runtime-envelope wording and rollout sequencing must be centralized by the lead integrator.

## Subagent Delegation Guidance
- Use subagents for bundle-layout drafting, Swift runner contract drafting, and CI matrix drafting when those pieces do not conflict.
- Keep the runtime contract, fallback policy, and rollout order centralized.
- Require each subagent handoff to include the exact assumptions about platform support, bundle paths, and failure handling.
