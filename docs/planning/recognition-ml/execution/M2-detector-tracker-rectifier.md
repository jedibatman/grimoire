# Milestone 2: Detector, Tracker, And Rectifier

## Goal
Define the execution plan for the learned scene-detection and per-card geometry layer that sits behind the current single-image recognition adapter. This milestone is about the plan for building the detector, track association, rectification, and layout routing stack, not implementing the models yet.

## Exit Gate
This milestone is complete only when the detector/tracker/rectifier plan is detailed enough that an implementation team can start work without reopening architectural questions, and when the plan explicitly preserves the current `match|no_match` envelope, the existing failure taxonomy, and the browser trust boundary.

## Dependencies On Earlier Milestones
- Milestone 0 must define the compatibility shell, execution package conventions, and subagent workflow.
- Milestone 1 must define dataset schemas, curation workflow, layout inventory, and leakage checks.
- The seeded architecture decisions must remain locked:
  - Oracle-first recognition
  - detection and rectification before segmentation
  - current single-card adapter as a compatibility boundary, not the model design center

## In-Scope Work
- Plan the detector family comparison and selection path.
- Plan the rectification geometry pipeline and failure handling.
- Plan track association and how single-photo requests collapse to a one-frame track.
- Plan the layout-family router and fail-closed behavior for unsupported layouts.
- Define the artifacts, evaluation inputs, and handoff points required to implement the stack later.

## Explicit Non-Goals
- No detector training implementation.
- No runtime code changes.
- No segmentation-first design.
- No print-ranker work.
- No browser or API contract changes.

## Preserved Product And Runtime Invariants
- The current public recognition envelope stays stable: `match|no_match`, `oracle_card_id`, `name`, `confidence`, `failure_reason`, and `message`.
- The current visible failure reasons remain the only user-facing taxonomy for this milestone.
- The browser flow remains trust-preserving: stage a photo, recognize explicitly, then confirm the exact print.
- The current single-card runtime seam stays an adapter over the broader architecture.
- The current control matcher remains the fallback path until the learned runner is ready later in the roadmap.

## Slice Breakdown

### Slice 2.1: Detector Benchmarking
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 data and split artifacts.
- Owned scope: benchmark plan for YOLO-style and DETR-style detector candidates.
- Required inputs: suite definitions, label schemas, and layout-family inventory.
- Required outputs: detector comparison matrix, selection criteria, and training/eval protocol.
- Merge point back to the lead integrator: one normalized detector recommendation with explicit tradeoffs.
- Validation responsibility: the lead integrator reconciles the final choice against gate wording and runtime constraints.

#### Tasks
- Define the detector problem statement as "this looks like a visible MTG card face in the scene," not OCR-level identity.
- Define benchmark splits and metrics for isolated cards, clutter, partial visibility, and video-scene samples.
- Define the control baseline and the preferred candidate family.
- Define the acceptance threshold for moving from benchmark comparison into implementation planning.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: detector-benchmarking-slice-brief`
- `parallel_with_siblings: yes`
- `centralized_with_lead: final detector family choice and wording of the gate`

### Slice 2.2: Geometry Refinement And Rectification
- `subagent-friendly: yes`
- Prerequisites: detector-output contract from Slice 2.1 and Milestone 1 annotation schema.
- Owned scope: quadrilateral fitting, corner ordering, homography, and rectification failure taxonomy.
- Required inputs: card-corner annotations, aspect-ratio policy, and failure-taxonomy rules.
- Required outputs: rectification spec, `framing_failure` mapping, and normalized crop contract.
- Merge point back to the lead integrator: one rectification contract that downstream OCR and ranking can consume.
- Validation responsibility: the lead integrator checks that the spec preserves the seeded rejection strategy.

#### Tasks
- Define how detector geometry becomes a rectification proposal.
- Define corner refinement rules and the minimum edge-support criteria.
- Define normalized output size and crop conventions.
- Define the exact conditions that map to `framing_failure`.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: rectification-and-framing-failure-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: final failure wording and external taxonomy mapping`

### Slice 2.3: Track Association And Single-Card Adapter
- `subagent-friendly: yes`
- Prerequisites: detector outputs and rectification contract.
- Owned scope: short-track association, frame grouping, and the current one-photo adapter behavior.
- Required inputs: per-frame detections, geometry outputs, and the current CLI request shape.
- Required outputs: track-level data model, single-frame grouping rule, and adapter contract notes.
- Merge point back to the lead integrator: one internal contract that can support both still-image and future video inputs.
- Validation responsibility: the lead integrator ensures the adapter remains a thin compatibility layer.

#### Tasks
- Define how nearby frames are associated into a track.
- Define how a single uploaded photo collapses to a one-frame track.
- Define the minimal track-level signals that must be preserved for later temporal fusion.
- Define the boundary between internal multi-instance support and the external single-result contract.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: track-association-and-adapter-contract`
- `parallel_with_siblings: yes`
- `centralized_with_lead: adapter boundary and current browser flow`

### Slice 2.4: Layout-Family Router
- `subagent-friendly: yes`
- Prerequisites: derived layout labels and layout-family mapping from Milestone 1.
- Owned scope: router behavior for supported, out-of-scope, and unsupported layout families.
- Required inputs: raw layout values, layout-family mapping, and support policy.
- Required outputs: routing spec, fail-closed rules, and reporting requirements for new raw layouts.
- Merge point back to the lead integrator: one layout-routing policy that can be versioned in the future recognition bundle.
- Validation responsibility: the lead integrator checks that no unsupported layout is silently folded into a supported bucket.

#### Tasks
- Define the supported families for initial deployment.
- Define how `physical_but_out_of_scope` and `unsupported_layout` fail closed.
- Define how new raw layout values surface in evaluation reports.
- Define the routing handoff to OCR and ranking stages.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: layout-family-router-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: supported-family list and fail-closed policy`

## Expected Artifacts And Deliverables
- Milestone implementation brief for the detector/tracker/rectifier stack.
- Detector benchmark matrix and candidate selection rationale.
- Rectification and failure taxonomy spec.
- Track association and adapter contract spec.
- Layout-family router spec.

## Acceptance Criteria
- The milestone doc is sufficient for implementation without reopening architecture questions.
- The plan preserves Oracle-first recognition and the current single-card adapter boundary.
- The plan makes `framing_failure`, `degraded_quality`, and `ambiguous_match` placement explicit.
- The plan explicitly states which parts can be delegated to subagents and which must be reconciled centrally.

## Test And Evaluation Requirements
- The plan must reference the seeded scene-detection gates from `docs/planning/recognition-ml/evaluation.md`.
- Seeded gate alignment:
  - Gate 2: Baseline learned recognizer ready
    - detector, tracker, and rectifier meet scene-detection gates
    - OCR title exact-match rate >= `88%`
    - `oracle_seen_print` top-5 >= `97%`
    - art-masked top-1 drop <= `3` points in early ablation
- The plan must preserve the current browser proof and smoke checks as compatibility tests.
- The plan must state that benchmark data comes from the curated dataset and split manifests, not temporary retention artifacts.

## Rollback Or Fallback Plan
- If detector-family selection is unclear, keep the control baseline as the comparison anchor and defer promotion.
- If geometry refinement cannot satisfy the rectification gates, keep the current adapter behavior and revisit the detector plan before implementation.
- If layout-family routing is ambiguous, fail closed and require manual fallback rather than broadening supported layouts.

## Risks And Stop-And-Replan Triggers
- Detector quality may look good on isolated cards but fail in clutter or overlap.
- Rectification may become unstable on angled or partially occluded cards.
- The internal contract may drift toward a single-image-only implementation instead of a reusable detector output.
- Stop and replan if a proposed detector or router would change the external recognition contract.

## Parallelization Plan
- This milestone is intended for parallel drafting across the four slices once Milestone 1 outputs are fixed.
- Detector benchmarking and geometry planning can proceed in parallel.
- Track association and layout routing can proceed in parallel after detector-output assumptions are frozen.
- The lead integrator must reconcile the final contract and wording across all slices before this milestone is considered complete.

## Subagent Delegation Guidance
- Use subagents for isolated slice drafting whenever the slice does not need the final wording from another slice.
- Keep the lead integrator responsible for final gate wording, external contract language, and any sentence that touches the user-visible taxonomy.
- When subagents are used, they should return a handoff artifact for each slice, not a merged milestone doc.
