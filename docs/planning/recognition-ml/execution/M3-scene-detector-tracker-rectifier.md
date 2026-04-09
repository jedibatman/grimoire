# Milestone 3: Scene Detector, Tracker, Rectifier, And Layout Routing

## Goal
Define the execution plan for the scene and photo handling layer that locates
visible card faces, rectifies them, and feeds them into the geometry-first
part localizer from Milestone 2. This milestone is about the plan for detector
selection, geometry, track association, and layout-family routing, not about
redefining how card identity is determined.

## Execution State
- `status`: planned
- `gate_status`: not_started
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: Milestone 2 identity-layer stabilization
- `next_checkpoint`: start only after the Milestone 2 part-localization contract is stable enough to serve as the fixed downstream contract
- `progress_note`: This milestone is intentionally queued behind M2 so scene and photo handling feed a stable geometry-first part-localization layer instead of forcing identity decisions into the detector stack.

## Exit Gate
This milestone is complete only when the scene-handling plan is detailed enough
that an implementation team can start without reopening architectural
questions, and when the combined Milestone 2 plus Milestone 3 path is capable
of satisfying Gate 2 from `docs/planning/recognition-ml/evaluation.md` without
weakening the current `match|no_match` envelope, the existing failure
taxonomy, or the browser trust boundary.

## Dependencies On Earlier Milestones
- Milestone 0 must define the compatibility shell, execution package
  conventions, and subagent workflow.
- Milestone 1 must define dataset schemas, curation workflow, layout inventory,
  and leakage checks.
- Milestone 2 must define the geometry-first part-localization layer,
  supported layout families, release-cohort scope, and the handoff contract
  for already-card inputs.
- The seeded architecture decisions must remain locked:
  - Oracle-first recognition
  - detection and rectification before segmentation
  - the scene stack feeds the identity layer; it does not replace it

## In-Scope Work
- Plan the detector family comparison and selection path.
- Plan the rectification geometry pipeline and failure handling.
- Plan track association and how single-photo requests collapse to a one-frame
  track.
- Plan the layout-family router and fail-closed behavior for unsupported
  layouts.
- Define the artifacts, evaluation inputs, and handoff points required to
  implement the stack later.

## Explicit Non-Goals
- No detector training implementation.
- No redesign of the Milestone 2 metadata extraction or lookup path.
- No segmentation-first design.
- No print-ranker work.
- No browser or API contract changes.

## Preserved Product And Runtime Invariants
- The current public recognition envelope stays stable: `match|no_match`,
  `oracle_card_id`, `name`, `confidence`, `failure_reason`, and `message`.
- The current visible failure reasons remain the only user-facing taxonomy for
  this milestone.
- The browser flow remains trust-preserving: stage a photo, recognize
  explicitly, then confirm the exact print.
- The current single-card runtime seam stays an adapter over the broader
  architecture.
- The current control matcher remains the fallback path until the learned
  runner is ready later in the roadmap.
- The scene stack may produce candidate card crops, but Oracle identity still
  comes from the part-localization and downstream lookup path defined in
  Milestone 2.

## Slice Breakdown

### Slice 3.1: Detector Benchmarking
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 data and split artifacts.
- Owned scope: benchmark plan for YOLO-style and DETR-style detector
  candidates.
- Required inputs: suite definitions, label schemas, and layout-family
  inventory.
- Required outputs: detector comparison matrix, selection criteria, and
  training and eval protocol.
- Merge point back to the lead integrator: one normalized detector
  recommendation with explicit tradeoffs.
- Validation responsibility: the lead integrator reconciles the final choice
  against Gate 2 wording and the Milestone 2 handoff contract.

#### Tasks
- Define the detector problem statement as "this looks like a visible MTG card
  face in the scene," not OCR-level identity.
- Define benchmark splits and metrics for isolated cards, clutter, partial
  visibility, and video-scene samples.
- Define the control baseline and the preferred candidate family.
- Define the acceptance threshold for moving from benchmark comparison into
  implementation planning.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: detector-benchmarking-slice-brief`
- `parallel_with_siblings: yes`
- `centralized_with_lead: final detector family choice and wording of the gate`

### Slice 3.2: Geometry Refinement And Rectification
- `subagent-friendly: yes`
- Prerequisites: detector-output contract from Slice 3.1 and Milestone 1
  annotation schema.
- Owned scope: quadrilateral fitting, corner ordering, homography, and
  rectification failure taxonomy.
- Required inputs: card-corner annotations, aspect-ratio policy, failure
  taxonomy rules, and the Milestone 2 already-card input contract.
- Required outputs: rectification spec, `framing_failure` mapping, and
  normalized crop contract.
- Merge point back to the lead integrator: one rectification contract that the
  Milestone 2 recognizer can consume directly.
- Validation responsibility: the lead integrator checks that the spec preserves
  the seeded rejection strategy.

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

### Slice 3.3: Track Association And Single-Card Adapter
- `subagent-friendly: yes`
- Prerequisites: detector outputs, rectification contract, and the Milestone 2
  recognizer handoff format.
- Owned scope: short-track association, frame grouping, and the current
  one-photo adapter behavior.
- Required inputs: per-frame detections, geometry outputs, per-card recognizer
  inputs, and the current CLI request shape.
- Required outputs: track-level data model, single-frame grouping rule, and
  adapter contract notes.
- Merge point back to the lead integrator: one internal contract that can
  support both still-image and future video inputs.
- Validation responsibility: the lead integrator ensures the adapter remains a
  thin compatibility layer and does not absorb identity logic.

#### Tasks
- Define how nearby frames are associated into a track.
- Define how a single uploaded photo collapses to a one-frame track.
- Define the minimal track-level signals that must be preserved for later
  temporal fusion.
- Define the boundary between internal multi-instance support and the external
  single-result contract.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: track-association-and-adapter-contract`
- `parallel_with_siblings: yes`
- `centralized_with_lead: adapter boundary and current browser flow`

### Slice 3.4: Layout-Family Router
- `subagent-friendly: yes`
- Prerequisites: derived layout labels, layout-family mapping from Milestone 1,
  and the Milestone 2 supported-family contract.
- Owned scope: router behavior for supported, out-of-scope, and unsupported
  layout families at the scene-handling layer.
- Required inputs: raw layout values, layout-family mapping, support policy,
  and downstream recognizer capabilities.
- Required outputs: routing spec, fail-closed rules, and reporting requirements
  for new raw layouts.
- Merge point back to the lead integrator: one layout-routing policy that feeds
  only supported already-card inputs into the Milestone 2 recognizer.
- Validation responsibility: the lead integrator checks that no unsupported
  layout is silently folded into a supported bucket.

#### Tasks
- Define the supported families for initial deployment.
- Define how `physical_but_out_of_scope` and `unsupported_layout` fail closed.
- Define how new raw layout values surface in evaluation reports.
- Define the routing handoff into the Milestone 2 anatomy-first recognizer.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: layout-family-router-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: supported-family list and fail-closed policy`

## Expected Artifacts And Deliverables
- Milestone implementation brief for the detector, tracker, rectifier, and
  layout-routing stack.
- Detector benchmark matrix and candidate selection rationale.
- Rectification and failure-taxonomy spec.
- Track association and adapter contract spec.
- Layout-family router spec.

## Acceptance Criteria
- The milestone doc is sufficient for implementation without reopening
  architecture questions.
- The plan preserves the anatomy-first Milestone 2 recognizer as the only card
  identity layer.
- The plan makes `framing_failure`, `degraded_quality`, and `ambiguous_match`
  placement explicit.
- The plan explicitly states which parts can be delegated to subagents and
  which must be reconciled centrally.

## Test And Evaluation Requirements
- The plan must reference the full seeded Gate 2 from
  `docs/planning/recognition-ml/evaluation.md`.
- Gate 2 alignment:
  - detector, tracker, and rectifier meet scene-detection gates
  - OCR title exact-match rate >= `88%`
  - `oracle_seen_print` top-5 >= `97%`
  - art-masked top-1 drop <= `3` points in early ablation
- The plan must preserve the current browser proof and smoke checks as
  compatibility tests.
- The plan must state that benchmark data comes from the curated dataset and
  split manifests, not temporary retention artifacts.

## Rollback Or Fallback Plan
- If detector-family selection is unclear, keep the control baseline as the
  comparison anchor and defer promotion.
- If geometry refinement cannot satisfy the rectification gates, keep the
  current adapter behavior and revisit the detector plan before implementation.
- If layout-family routing is ambiguous, fail closed and require manual
  fallback rather than broadening supported layouts.

## Risks And Stop-And-Replan Triggers
- Detector quality may look good on isolated cards but fail in clutter or
  overlap.
- Rectification may become unstable on angled or partially occluded cards.
- The scene stack may drift toward a single-image-only implementation instead of
  a reusable detector output and handoff layer.
- Stop and replan if a proposed detector or router would bypass the Milestone 2
  anatomy-first recognizer or change the external recognition contract.

## Parallelization Plan
- This milestone is intended for parallel drafting across the four slices once
  Milestone 2 outputs are fixed.
- Detector benchmarking and geometry planning can proceed in parallel.
- Track association and layout routing can proceed in parallel after
  detector-output assumptions are frozen.
- The lead integrator must reconcile the final contract, Gate 2 wording, and
  handoff language across all slices before this milestone is considered
  complete.

## Subagent Delegation Guidance
- Use subagents for isolated slice drafting whenever the slice does not need
  the final wording from another slice.
- Keep the lead integrator responsible for final gate wording, external
  contract language, and any sentence that touches the user-visible taxonomy or
  the Milestone 2 identity boundary.
- When subagents are used, they should return a handoff artifact for each
  slice, not a merged milestone doc.
