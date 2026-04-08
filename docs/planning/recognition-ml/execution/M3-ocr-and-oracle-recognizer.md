# Milestone 3: OCR And Oracle Recognizer

## Goal
Define the execution plan for the OCR, region-aware encoding, Oracle retrieval, and reranking stack that will sit behind the current rectified-card adapter. This milestone is about the plan for the learned Oracle recognizer, not implementing the model pipeline yet.

## Exit Gate
This milestone is complete only when the OCR and Oracle-recognition plan is detailed enough that an implementation team can begin without unresolved architecture questions, and when the plan keeps Oracle-first recognition, art-invariance guardrails, and the current browser confirmation flow intact.

## Dependencies On Earlier Milestones
- Milestone 0 must define the execution package conventions and subagent workflow.
- Milestone 1 must define the data schemas, derived labels, and split policy.
- Milestone 2 must define the detector, rectification, and layout-routing contracts.
- The seeded architecture decisions must remain locked:
  - Oracle recognition first
  - art is auxiliary, not primary
  - OCR and structure outrank artwork for the Oracle decision

## In-Scope Work
- Plan the OCR extraction path over rectified crops.
- Plan the region-aware non-art encoder and attribute heads.
- Plan Oracle prototype indexing and retrieval.
- Plan the reranker, feature weighting, and ablation reporting.
- Define the artifacts, evaluation inputs, and handoff points required to implement the stack later.

## Explicit Non-Goals
- No training implementation.
- No Core ML export work yet.
- No print-level reranker implementation.
- No segmentation-first design.
- No changes to the current public recognition response shape.

## Preserved Product And Runtime Invariants
- The current public recognition envelope stays stable: `match|no_match`, `oracle_card_id`, `name`, `confidence`, `failure_reason`, and `message`.
- The current visible failure reasons remain the only user-facing taxonomy for this milestone.
- The browser flow remains trust-preserving: staged photo, explicit recognition, explicit print confirmation.
- The current single-card runtime seam stays a compatibility adapter.
- The current control matcher remains the fallback path until the later native learned runner is ready.

## Slice Breakdown

### Slice 3.1: OCR Extraction
- `subagent-friendly: yes`
- Prerequisites: rectified crop contract from Milestone 2 and OCR-region labels from Milestone 1.
- Owned scope: OCR region extraction, text normalization, and structured OCR outputs.
- Required inputs: rectified crop spec, OCR region polygons, and target text fields.
- Required outputs: OCR integration plan, structured feature schema, and region-confidence rules.
- Merge point back to the lead integrator: one OCR contract that downstream retrieval and reranking can consume.
- Validation responsibility: the lead integrator confirms OCR stays primary evidence for Oracle decisions when readable.

#### Tasks
- Define the Vision OCR integration path over rectified crops.
- Define how title, mana cost, type line, rules text, and collector strip are extracted.
- Define the normalization rules for OCR text and confidence.
- Define the fallback behavior when OCR is weak or absent.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: OCR-extraction-contract`
- `parallel_with_siblings: yes`
- `centralized_with_lead: OCR priority ordering and downstream contract wording`

### Slice 3.2: Non-Art Encoder And Attribute Heads
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 derived-label schema and Milestone 2 layout-family contract.
- Owned scope: shared encoder inputs, auxiliary heads, and art-invariance augmentation policy.
- Required inputs: rectified crops, non-art region definitions, and label vocabularies.
- Required outputs: encoder training plan, augmentation policy, and attribute-head spec.
- Merge point back to the lead integrator: one encoder feature contract for retrieval and reranking.
- Validation responsibility: the lead integrator checks that art remains auxiliary and never dominates the Oracle decision.

#### Tasks
- Define the non-art input regions and excluded regions.
- Define the augmentation policy, including art masking and blur.
- Define the auxiliary attribute heads and how they narrow candidates.
- Define the promotion rule between a larger baseline encoder and a smaller latency candidate.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: non-art-encoder-and-attribute-head-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: art-invariance guardrails and promotion rule`

### Slice 3.3: Oracle Retrieval Index
- `subagent-friendly: yes`
- Prerequisites: Tier A and Tier B label flows and the layout-family map.
- Owned scope: Oracle prototype construction, indexing, and candidate prefiltering.
- Required inputs: Oracle labels, prototype source captures, and layout-family metadata.
- Required outputs: prototype-index build plan, retrieval contract, and top-k candidate policy.
- Merge point back to the lead integrator: one retrieval specification that the reranker can consume.
- Validation responsibility: the lead integrator ensures the index is built at the Oracle-card level, not the print level.

#### Tasks
- Define Oracle prototype generation from curated captures.
- Define how prototypes are grouped by layout family.
- Define attribute and layout prefiltering before retrieval.
- Define the top-k cut passed to reranking.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: oracle-retrieval-index-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: Oracle-first retrieval semantics`

### Slice 3.4: Reranker And Ablation Reporting
- `subagent-friendly: yes`
- Prerequisites: OCR contract, encoder feature contract, and retrieval index contract.
- Owned scope: reranker features, score weights, rejection pressure, and ablation outputs.
- Required inputs: OCR features, embedding similarity, attributes, layout family, and quality signals.
- Required outputs: reranker plan, default weights, and early ablation-report format.
- Merge point back to the lead integrator: one scoring policy that feeds the later calibration milestone.
- Validation responsibility: the lead integrator confirms the plan preserves Oracle-first ranking and rejects art-dependent behavior.

#### Tasks
- Define the weighted reranker inputs and default weight emphasis.
- Define how contradictory OCR or attribute signals penalize a candidate.
- Define how art/context similarity is capped and defaulted early on.
- Define the artifact format for art-masked and art-blurred ablation reporting.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: reranker-and-ablation-reporting-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: reranker weights and final rejection semantics`

## Expected Artifacts And Deliverables
- OCR integration brief.
- Non-art encoder and attribute-head specification.
- Oracle prototype-index specification.
- Reranker and ablation-report specification.

## Acceptance Criteria
- The milestone doc is sufficient for implementation without reopening architecture questions.
- The plan preserves Oracle-first recognition and the art-invariance guardrails from the seeded architecture.
- The plan makes explicit that OCR and structure outrank artwork for the Oracle decision.
- The plan explicitly states which parts can be delegated to subagents and which must be reconciled centrally.

## Test And Evaluation Requirements
- The plan must reference the seeded OCR and Oracle-ranking gates from `docs/planning/recognition-ml/evaluation.md`.
- Seeded gate alignment:
  - Gate 2: Baseline learned recognizer ready
    - OCR title exact-match rate >= `88%`
    - `oracle_seen_print` top-5 >= `97%`
    - art-masked top-1 drop <= `3` points in early ablation
  - Gate 3: Calibrated rejection ready
    - false-match rate <= `1.0%` at `90%` coverage
    - taxonomy accuracy >= `85%`
    - hard-negative suite present with required composition
    - temporal-fusion evaluation is present for `scene_video_multicard`
- The plan must state that art-masked and art-blurred ablations are required before promotion.
- The plan must preserve the existing browser proof and smoke checks as compatibility tests.

## Rollback Or Fallback Plan
- If OCR quality is not strong enough, keep the reranker conservative and reject rather than guess.
- If encoder features appear art-dependent, keep art/context similarity at zero in the first promotion step.
- If retrieval quality is unstable, preserve the control matcher path and re-open the retrieval plan before implementation.

## Risks And Stop-And-Replan Triggers
- OCR may add noise instead of signal on degraded captures.
- The non-art encoder may underperform on visually difficult cards.
- Retrieval may overfit to art or print-specific cues instead of Oracle identity.
- Stop and replan if any proposed scoring policy would weaken Oracle-first matching or require print-first behavior.

## Parallelization Plan
- This milestone is intended for parallel drafting across the four slices once Milestone 2 outputs are fixed.
- OCR extraction and retrieval-index planning can proceed in parallel.
- Encoder planning and reranker planning can proceed in parallel after the feature contract is frozen.
- The lead integrator must reconcile the final scoring language, gate wording, and compatibility boundaries before completion.

## Subagent Delegation Guidance
- Use subagents for isolated slice drafting whenever a slice does not depend on the final wording from another slice.
- Keep the lead integrator responsible for final Oracle-first language, art-invariance guardrails, and any sentence that affects the user-visible failure behavior.
- When subagents are used, they should return a handoff artifact for each slice, not a merged milestone doc.
