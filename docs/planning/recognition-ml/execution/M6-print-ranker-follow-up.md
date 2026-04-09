# Milestone 6: Print-Ranker Follow-up

## Goal
Add a print-level follow-up plan that sits strictly behind Oracle-first recognition. This milestone is planning-only and must not widen the current user trust boundary, automation behavior, or recognition runtime contract.

## Execution State
- `status`: planned
- `gate_status`: not_started
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: Milestone 5 is not complete
- `next_checkpoint`: revisit only after Oracle-first recognition is stable and calibrated in the learned runner
- `progress_note`: Print ranking remains intentionally downstream so it cannot distort the Oracle-first identity boundary or create pressure to overfit tiny print-only cues too early.

## Exit Gate
- Oracle baseline metrics remain intact relative to the Milestone 5 learned runner.
- Print-level metrics are reported separately from Oracle metrics.
- The print follow-up does not widen the initial trust boundary or bypass explicit print confirmation.
- The current `match|no_match` envelope, visible failure reasons, health probe semantics, and browser flow remain unchanged.

## Seeded Gate Wording
### Gate 4: Print-ranker follow-up ready
- Oracle baseline passes all launch gates
- print-follow-up metrics are reported separately and do not regress Oracle launch behavior

## Dependencies
- Milestone 5 must be complete or explicitly rolled back to the legacy control runner.
- The Oracle-first recognizer, calibration artifacts, and bundle versioning rules must already exist.
- The current browser flow on `/catalog/mtg/cards` must still stage a photo, recognize explicitly, and stop at print confirmation.

## In-Scope Work
- Planning for print-level ranking that consumes successful Oracle matches only.
- Planning for print-specific data additions needed to rank or present likely prints after an Oracle match.
- Planning for additive UI presentation of print candidates without auto-selecting or auto-saving a print.

## Explicit Non-Goals
- Do not change Oracle-card recognition to print-first recognition.
- Do not auto-create or auto-edit collection rows.
- Do not skip the explicit `Add this print` confirmation step.
- Do not add new public routes, auth boundaries, or retention behavior.
- Do not change the stable recognition response envelope.

## Preserved Product And Runtime Invariants
- The browser recognition flow remains explicit and trust-preserving.
- `recognizer health` and `recognizer recognize` remain the compatibility contract.
- `GET /api/health/recognition` remains the additive operator probe.
- The legacy Rust matcher remains the control and fallback path until the learned runner has proven parity and Milestone 5 is accepted.
- Print ranking stays subordinate to Oracle recognition and must never alter the Oracle decision boundary.

## Slice Breakdown

### Slice 6.1: Print-level data additions
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 labeling and Milestone 3 Oracle retrieval artifacts.
- Owned scope: planning for additional print-level labels, metadata joins, and training/eval inputs for later print ranking.
- Required inputs: local catalog print metadata, OCR targets, and Oracle-level success cases.
- Required outputs: a print-data extension plan with field definitions, provenance rules, and split policy.
- Merge point back to lead integrator: after the print data fields and split rules are normalized against the Oracle-first contract.
- Validation responsibility: lead integrator checks that nothing in the data plan changes the Oracle launch gates.
- Tasks:
  - Delegate-friendly: define print-follow-up metric families and the exact data needed to compute them.
  - Delegate-friendly: define which print fields are additive only and which are excluded from the first follow-up slice.
  - Centralized: confirm the print data plan cannot affect Oracle acceptance or rejection.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: print-level-data-additions-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: Oracle launch-gate preservation and additive-only print-data policy`

### Slice 6.2: Print reranker
- `subagent-friendly: yes`
- Prerequisites: print-level data additions and Oracle-first calibration artifacts.
- Owned scope: planning for a print-level reranker that runs only after Oracle success.
- Required inputs: Oracle match output, print metadata, OCR evidence, and print-level labels.
- Required outputs: reranker feature list, scoring policy, and separate print-level reporting requirements.
- Merge point back to lead integrator: after reranker features and scoring rules are shown to be additive only.
- Validation responsibility: lead integrator verifies that Oracle scores and Oracle rejection remain the primary gate.
- Tasks:
  - Delegate-friendly: define the candidate-print ordering logic and the features it may use.
  - Delegate-friendly: define how to report print confidence without confusing it with Oracle confidence.
  - Centralized: lock the rule that print ranking never changes the Oracle `match` or `no_match` decision.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: print-reranker-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: Oracle-first scoring boundary and separation of Oracle versus print confidence`

### Slice 6.3: Confirmation-UI presentation
- `subagent-friendly: no`
- Prerequisites: print reranker plan and existing catalog confirmation UI.
- Owned scope: preserve the current explicit confirmation UX while allowing additive print candidate presentation.
- Required inputs: print reranker outputs, existing confirmation screen, and current browser trust boundary.
- Required outputs: UI plan for candidate presentation, copy, and failure-safe fallback behavior.
- Merge point back to lead integrator: after the UI plan is validated against the no-auto-save rule.
- Validation responsibility: lead integrator owns the browser-boundary check and confirms no new save path is introduced.
- Tasks:
  - Centralized: keep the `Add this print` step explicit and dominant.
  - Centralized: define any candidate-print presentation as advisory only.
  - Not delegate-friendly: decide whether the confirmation screen should surface one print candidate, several candidates, or none when confidence is insufficient.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: no`
- `expected_handoff_artifact: confirmation-UI-presentation-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: user-facing trust boundary, explicit confirmation, and no-auto-save behavior`

## Expected Artifacts And Deliverables
- A print-ranker follow-up execution note that can be used as the implementation contract for a later milestone.
- Separate metric definitions for Oracle and print evaluation.
- A UI behavior spec that preserves explicit confirmation and no-auto-save semantics.

## Acceptance Criteria
- The document is specific enough that a later implementer can build the print follow-up without reopening Oracle-first decisions.
- The document clearly states that Oracle metrics remain the launch gate and print metrics are separate.
- The document explicitly preserves the current browser and runtime invariants.

## Test And Evaluation Requirements
- Any later implementation must report print metrics separately from Oracle metrics.
- Any later implementation must prove Oracle launch gates still pass unchanged before print follow-up is considered complete.
- Any later implementation must preserve the current browser proof that recognition still stops at explicit confirmation.

## Rollback Or Fallback Plan
- If print follow-up work threatens Oracle baseline metrics, stop the milestone and revert to Oracle-only output.
- If print ranking requires broader OCR or annotation than expected, keep the plan additive and defer the print layer rather than weakening Oracle launch gates.
- If UI presentation adds ambiguity, remove it and keep the current single-candidate confirmation flow.

## Risks And Stop-And-Replan Triggers
- Print pressure can leak back into Oracle ranking and weaken trust boundaries.
- Tiny print features may require more annotation or OCR than this follow-up can safely assume.
- Candidate-print presentation may accidentally look like an automatic save path.
- Stop and replan if Oracle metrics degrade, if explicit confirmation is obscured, or if print ranking needs to override Oracle scoring.

## Parallelization Plan
- This milestone is parallelizable at the slice level only.
- Slice 6.1 and Slice 6.2 can be planned in parallel once the Oracle-first boundary is restated.
- Slice 6.3 should remain centralized because it touches the user-facing trust boundary.

## Subagent Delegation Guidance
- Use subagents for Slice 6.1 and Slice 6.2 when drafting print data and print reranker specifics.
- Keep the lead integrator responsible for cross-slice consistency, especially the rule that print ranking cannot alter Oracle recognition.
- Use no subagent for Slice 6.3 unless the UI plan is being reviewed only for copy or layout alternatives; the final trust-boundary decision stays centralized.

## Milestone Closeout
- Record the final print-follow-up scope as additive-only.
- Record the Oracle baseline metrics used as the pass/fail reference.
- Record any deferred questions that must not be reopened until after Milestone 6 acceptance.
