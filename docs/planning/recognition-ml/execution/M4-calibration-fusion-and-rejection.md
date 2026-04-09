# Milestone 4: Calibration, Fusion, And Rejection Hardening

## Goal
Turn the learned recognizer into a calibrated decision system that can reject honestly, fuse evidence across short tracks, and report failure behavior with stable taxonomy and reproducible metrics.

## Execution State
- `status`: planned
- `gate_status`: not_started
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: Milestone 3 is not complete
- `next_checkpoint`: wait for a promotable detector-plus-identity path before freezing calibration and fusion work
- `progress_note`: Calibration and rejection hardening remain downstream of the anatomy-first recognizer and the scene pipeline, so this milestone should not move until both upstream contracts are stable.

## Exit Gate
This milestone is complete only when Gate 3 from `docs/planning/recognition-ml/evaluation.md` is satisfied:

- false-match rate <= `1.0%` at `90%` coverage
- taxonomy accuracy >= `85%`
- hard-negative suite present with required composition
- temporal-fusion evaluation is present for `scene_video_multicard`

## Dependencies
- Milestone 0 has locked the compatibility shell and execution-package conventions.
- Milestone 1 has materialized the benchmark suites and leakage checks.
- Milestone 2 has produced the anatomy-first OCR, metadata lookup, and supporting-signal identity layer.
- Milestone 3 has produced the detector, track, rectification, and layout-routing contract that feeds Milestone 2.

## In-Scope Work
- Define and freeze calibration on validation data only.
- Add temporal fusion over short tracks and preserve the one-frame behavior for the current single-photo adapter.
- Mine and classify hard negatives, especially open-set and near-neighbor failures.
- Produce milestone reports that break down behavior by suite, layout family, and failure taxonomy.

## Explicit Non-Goals
- Do not change the public `match|no_match` response envelope.
- Do not add new user-visible failure reasons.
- Do not widen the browser trust boundary or auto-save any collection rows.
- Do not start segmentation research unless the seeded trigger criteria are already met.

## Preserved Product And Runtime Invariants
- `GET /api/health/recognition` remains the additive operator probe and keeps the same degraded-state semantics.
- The current browser flow still stages a photo, recognizes explicitly, and ends at explicit Oracle-card confirmation.
- The current Rust matcher remains the control and fallback path until Milestone 5 completes.
- The Elixir boundary continues to normalize runtime responses and surface only stable public fields to the UI.

## Slice Breakdown

### Slice 4.1: Threshold Calibration
- `subagent-friendly: no`
- Prerequisites: Milestones 1 to 3 complete and a frozen validation split exists.
- Owned scope: calibration policy, score-threshold semantics, and frozen calibration artifacts.
- Required inputs: reranker scores, OCR signals, validation-suite outputs, and hard-negative slices.
- Required outputs: versioned `calibration.json`, documented threshold semantics, and a reproducible calibration procedure.
- Merge point: lead integrator approves the frozen thresholds before any test evaluation.
- Validation responsibility: the lead integrator signs off on the canonical match threshold and ambiguity margin.

#### Tasks
- Define the validation-only calibration workflow for `match_threshold` and `ambiguity_margin`.
- Define the freeze point so thresholds cannot be retuned after final test evaluation.
- Define the report fields that must capture calibration version and threshold provenance.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: no`
- `expected_handoff_artifact: calibration-workflow-and-threshold-policy`
- `parallel_with_siblings: no`
- `centralized_with_lead: canonical threshold definitions, calibration freeze point, and Gate 3 wording`

### Slice 4.2: Temporal Fusion
- `subagent-friendly: yes`
- Prerequisites: calibrated single-frame scores and per-track recognition outputs from Milestone 3.
- Owned scope: track-level aggregation, early-commit policy, and disagreement accounting.
- Required inputs: per-frame reranker scores, OCR agreement, quality signals, and track identity.
- Required outputs: track-level fused decisions, early-commit thresholds, and fusion diagnostics.
- Merge point: lead integrator reconciles single-frame and track-level semantics against the existing adapter contract.
- Validation responsibility: the lead integrator verifies that the single-photo adapter behaves as a one-frame track.

#### Tasks
- Define track-level fusion inputs and the commit policy for stable agreement versus a sharp contradictory frame.
- Define how glare, blur, and unstable corners are downweighted during fusion.
- Define the temporal-fusion evaluation reporting required for `scene_video_multicard`.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: temporal-fusion-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: preservation of one-frame adapter semantics and final commit policy`

### Slice 4.3: Hard-Negative Mining
- `subagent-friendly: yes`
- Prerequisites: benchmark suites and false-positive clusters from prior milestones.
- Owned scope: mining loop design, taxonomy labels, and hard-negative composition rules.
- Required inputs: degraded captures, lookalike cards, non-card negatives, and false-positive clusters.
- Required outputs: mined hard-negative candidate sets, taxonomy confusion summaries, and updated negative-sampling guidance.
- Merge point: lead integrator approves which mined failures become the next iteration’s training or evaluation data.
- Validation responsibility: the lead integrator confirms the required hard-negative composition is present in the suite.

#### Tasks
- Define the false-positive mining loop and how it feeds back into Tier D.
- Define the hard-negative subset breakdowns required in every milestone report.
- Define the stable reason buckets for rejection taxonomy reporting.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: hard-negative-mining-and-taxonomy-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: required hard-negative composition and stable rejection buckets`

### Slice 4.4: Reporting Harness
- `subagent-friendly: yes`
- Prerequisites: calibration, fusion, and mining formats are frozen.
- Owned scope: milestone reporting format, machine-readable exports, and comparison tables.
- Required inputs: model version, dataset and split hashes, calibration version, and suite outputs.
- Required outputs: Markdown report plus JSON companion file for every evaluation run.
- Merge point: lead integrator signs off on the canonical report shape and the signoff checklist.
- Validation responsibility: the lead integrator verifies report completeness against the seeded evaluation spec.

#### Tasks
- Define the Markdown and JSON report contents, including suite tables, latency tables, and cluster summaries.
- Define the per-layout-family and per-layout reporting requirements.
- Define how report outputs are stored in the future ML workspace.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: reporting-harness-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: canonical report schema, required hashes, and milestone signoff checklist`

## Acceptance Criteria
- Calibration thresholds are frozen from validation only and can be reproduced from recorded inputs.
- Temporal fusion improves track-level behavior without breaking the current single-photo contract.
- The hard-negative suite is present with the seeded composition and is reported separately.
- Report outputs include every field required by `evaluation.md`.

## Test And Evaluation Requirements
- Run the Gate 3 evaluation set and record the exact false-match rate at `90%` coverage.
- Verify taxonomy accuracy against the hard-negative suite.
- Verify temporal-fusion evaluation exists for `scene_video_multicard`.
- Verify that report artifacts include model version, dataset hash, split hash, and calibration version.

## Rollback Or Fallback Plan
- If calibration degrades honest rejection, keep the previous frozen thresholds and do not promote the new calibration version.
- If fusion increases ambiguity or false matches, disable temporal fusion and fall back to single-frame scoring for the adapter path.
- If hard-negative mining is noisy, keep the prior mined set and retrain only after review.

## Risks And Stop-And-Replan Triggers
- A false-match reduction that only appears at the cost of degraded rejection is a stop condition.
- If temporal fusion helps on tracks but hurts the one-frame adapter, stop and replan the adapter semantics.
- If the hard-negative suite cannot be kept representative, stop and replan the suite composition before promotion.

## Parallelization Plan
- Calibration, hard-negative mining, and reporting-harness drafting can proceed in parallel once the frozen validation split is available.
- Temporal fusion should be drafted in a separate workstream because it depends on track-level inputs rather than calibration semantics.
- Final gate language and report schema must be centralized by the lead integrator before signoff.

## Subagent Delegation Guidance
- Use subagents for calibration scaffolding, mining taxonomy drafts, and report-template drafting when those outputs do not conflict.
- Keep the canonical threshold definitions and final milestone gate wording centralized.
- Require each subagent handoff to include a short evidence list and the exact files or artifacts it owns.
