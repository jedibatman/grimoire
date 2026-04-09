# Milestone 7: Segmentation Research

## Goal
Define an opt-in segmentation research plan that is evidence-driven and only activates if post-launch error analysis shows the seeded triggers from `architecture.md`. This milestone is planning-only and must not become the default production path.

## Execution State
- `status`: planned
- `gate_status`: not_started
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: post-launch trigger evidence does not exist yet
- `next_checkpoint`: leave deferred unless measured residual failures justify entering the milestone later
- `progress_note`: Segmentation remains explicitly out of the default path and should only be activated if production evidence shows the detector-plus-rectification approach has a persistent residual gap.

## Exit Gate
- This milestone is entered only if post-launch error analysis shows one of the seeded segmentation triggers.
- The plan clearly distinguishes R&D from production scope.
- The plan preserves the current recognition contract, browser flow, and control/fallback runtime path.
- The plan ends with a clear adopt-or-reject memo format rather than an open-ended research queue.

## Seeded Gate Wording
### Gate 5: Segmentation research justified
- entered only if post-launch error analysis shows segmentation triggers from `architecture.md`

## Dependencies
- Milestone 5 must be complete, with Oracle-first recognition already operational behind the existing compatibility shell.
- Milestone 6 must already be defined or explicitly deferred so segmentation cannot be mistaken for print ranking work.
- Error analysis from earlier milestones must be available to justify whether segmentation is worth starting.

## In-Scope Work
- Planning for a segmentation R&D subset and experiment flow.
- Planning for a prototype branch only when the architecture trigger conditions are met.
- Planning for an adopt-or-reject decision memo based on measured residual failures.

## Explicit Non-Goals
- Do not make segmentation the default recognition backbone.
- Do not weaken the detector-plus-rectification-first architecture.
- Do not change the stable `match|no_match` envelope or failure taxonomy.
- Do not add new runtime routes, auth boundaries, or browser behaviors.
- Do not imply that segmentation is required for launch or for print follow-up.

## Preserved Product And Runtime Invariants
- The current single-card browser flow remains explicit and trust-preserving.
- The current health probe semantics remain unchanged.
- The current runtime compatibility shell remains the same, including the legacy control path and any learned-runner fallback path.
- The user-facing failure reasons remain `degraded_quality`, `ambiguous_match`, and `framing_failure`.
- Segmentation research must not change the Oracle-first decision boundary unless it is later promoted through a separate approved milestone.

## Slice Breakdown

### Slice 7.1: Trigger validation
- `subagent-friendly: yes`
- Prerequisites: post-launch error analysis and architecture trigger definitions.
- Owned scope: evidence review that determines whether segmentation should start at all.
- Required inputs: failure-cluster reports, residual error distributions, and the seeded trigger thresholds.
- Required outputs: a binary start-or-do-not-start recommendation with supporting evidence.
- Merge point back to lead integrator: after trigger validation is reconciled into a single milestone entry decision.
- Validation responsibility: lead integrator confirms the triggers are grounded in measured failure clusters, not intuition.
- Tasks:
  - Delegate-friendly: analyze which residual failures map to clutter, overlap, or corner-refinement issues.
  - Delegate-friendly: compare measured failure clusters with the trigger language in `architecture.md`.
  - Centralized: decide whether the milestone is allowed to proceed.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: segmentation-trigger-validation-memo`
- `parallel_with_siblings: yes`
- `centralized_with_lead: final start-or-do-not-start decision for the milestone`

### Slice 7.2: R&D dataset subset
- `subagent-friendly: yes`
- Prerequisites: trigger validation approves starting segmentation research.
- Owned scope: planning for a focused R&D subset with masks or dense annotations.
- Required inputs: approved trigger rationale, segmentation research goals, and the existing data schema.
- Required outputs: dataset-scope definition, annotation requirements, and sampling rules for the R&D subset.
- Merge point back to lead integrator: after the R&D subset is scoped tightly enough to avoid contaminating production planning.
- Validation responsibility: lead integrator checks that the subset remains isolated from production training and evaluation gates.
- Tasks:
  - Delegate-friendly: define the minimal annotation set needed for prototype experiments.
  - Delegate-friendly: define which capture types belong in the R&D subset and which do not.
  - Centralized: keep the subset opt-in and ensure it does not become a hidden production dependency.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: segmentation-r-and-d-subset-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: isolation from production gates and preservation of opt-in scope`

### Slice 7.3: Prototype and decision memo
- `subagent-friendly: no`
- Prerequisites: trigger validation and R&D subset planning are complete.
- Owned scope: the final prototype-evaluation framing and the adopt-or-reject memo.
- Required inputs: residual failure analysis, R&D subset definition, and prototype success criteria.
- Required outputs: a decision memo that recommends adopt or reject and states why.
- Merge point back to lead integrator: after the memo is written and the decision is closed.
- Validation responsibility: lead integrator owns the final recommendation because it affects the production architecture.
- Tasks:
  - Centralized: define the exact prototype question segmentation must answer.
  - Centralized: define the evidence threshold required to promote segmentation.
  - Centralized: write the adopt-or-reject memo and document the decision boundary.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: no`
- `expected_handoff_artifact: adopt-or-reject-decision-memo`
- `parallel_with_siblings: no`
- `centralized_with_lead: production-architecture decision boundary and final recommendation`

## Expected Artifacts And Deliverables
- A segmentation research trigger memo.
- A scoped R&D data plan if and only if the triggers justify starting.
- A final adopt-or-reject decision memo with evidence references.

## Acceptance Criteria
- The milestone remains opt-in and evidence-driven.
- The document makes it impossible to treat segmentation as a default phase-1 or phase-2 dependency.
- The document preserves the current runtime, browser, and failure-taxonomy invariants.
- The document leaves no ambiguity about the final adopt-or-reject decision format.

## Test And Evaluation Requirements
- Any later segmentation prototype must be evaluated against the same failure clusters used to justify the milestone.
- Any later segmentation work must prove it improves the targeted residual failures rather than only improving aggregate metrics.
- Any later implementation must preserve the existing `match|no_match` contract and browser confirmation flow.

## Rollback Or Fallback Plan
- If the trigger evidence is weak, do not start the milestone.
- If the prototype increases complexity without improving the relevant failure clusters, reject the segmentation path and return to non-segmentation planning.
- If segmentation planning threatens the Oracle-first contract, stop and revert to the existing detector-plus-rectification architecture.

## Risks And Stop-And-Replan Triggers
- Segmentation may consume annotation cost without materially reducing the current failure clusters.
- The research branch may drift into a new default architecture even though the docs say it is opt-in.
- Prototype gains may be difficult to serve without breaking the current runtime envelope.
- Stop and replan if the evidence does not meet the seeded trigger thresholds, if the R&D subset starts looking like production data, or if the adopt-or-reject memo cannot be written crisply.

## Parallelization Plan
- This milestone is parallelizable only before the final decision memo.
- Slice 7.1 and Slice 7.2 can be developed in parallel after the post-launch evidence is available.
- Slice 7.3 should stay centralized because it closes the research decision.

## Subagent Delegation Guidance
- Use subagents for Slice 7.1 and Slice 7.2 to gather evidence and draft the narrow R&D subset definition.
- Keep the lead integrator responsible for the adopt-or-reject memo and for any wording that could be read as changing the production architecture.
- Prefer explicit subagent language in any later implementation plan when segmentation work is revisited, but only if the work can be delegated without splitting the decision boundary.

## Milestone Closeout
- Record whether segmentation was approved to start or rejected.
- Record the failure-cluster evidence that justified the decision.
- Record any follow-up research questions without turning them into hidden implementation commitments.
