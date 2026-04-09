# Milestone 0: Contract And Scaffolding

## Goal
Create the execution scaffolding for the learned recognition program without changing the current recognition system. This milestone exists to lock the compatibility shell, define the ML workspace and reporting structure, and make later milestone execution explicit and bounded.

## Execution State
- `status`: completed
- `gate_status`: met
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: none
- `next_checkpoint`: none
- `progress_note`: The execution package, compatibility shell, durable `compare` mode decision, and milestone scaffolding are locked well enough to start Milestone 1 without reopening product direction.

## Exit Gate
This milestone is complete when:
- the execution-plan package exists and is internally consistent
- the compatibility shell is documented and ready for implementation work in later milestones
- the ML workspace, artifact naming, and report conventions are defined
- the milestone docs explicitly preserve the current runtime and browser invariants
- subagent-friendly slices and task handoffs are called out clearly enough for parallel execution in later milestones

## Dependencies On Earlier Milestones
- Seeded planning docs in `docs/planning/recognition-ml/`
- Current recognition boundary in `src/lib/grimoire/recognition.ex`
- Current runtime adapter in `src/lib/grimoire/recognition/runtime.ex`
- Current browser trust boundary in `src/lib/grimoire_web/live/catalog_live/index.ex`
- Current control runtime and contract tests in `native/recognizer/`

## In-Scope Work
- Define the execution package structure and execution conventions
- Define the compatibility shell for `legacy`, `learned`, and `compare` runner modes
- Define the ML workspace layout, artifact naming, and versioning rules
- Define reporting conventions for milestone closeout and evaluation outputs
- Encode explicit subagent delegation guidance for later milestone execution
- Lock `compare` as a durable operator mode for ongoing regression detection and
  model improvement, not only as a migration aid

## Explicit Non-Goals
- Do not build the learned model stack
- Do not change the current browser flow or user-visible recognition behavior
- Do not change the current `match|no_match` envelope
- Do not change the current failure taxonomy
- Do not replace the Rust control matcher in this milestone

## Preserved Product And Runtime Invariants
- The current user flow remains staged upload -> recognize -> explicit print confirmation or manual fallback
- The current response envelope remains `match|no_match` with `oracle_card_id`, `name`, `confidence`, `failure_reason`, and `message`
- The current visible failure reasons remain `degraded_quality`, `ambiguous_match`, and `framing_failure`
- `GET /api/health/recognition` remains the additive operator probe
- The current Rust matcher remains the control and fallback path until Milestone 5 completes
- The browser must continue to require explicit print confirmation before any collection write

## Slice Breakdown

### Slice 0.1: Runtime Compatibility Shell
- `subagent-friendly: yes`
- Prerequisite: seeded docs and current recognition boundary review
- Owned scope: how the later learned runner will plug into the existing Elixir boundary without changing product behavior
- Required inputs: current request/result/runtime modules, current health controller, current smoke tests
- Required outputs: milestone doc language for runner modes, fallback policy, and contract preservation
- Merge point back to the lead integrator: one canonical compatibility-shell narrative for the whole package
- Validation responsibility: lead integrator reconciles wording against seeded runtime-integration and evaluation docs

Tasks:
- Task 0.1.1 `delegable: yes`, `parallelizable: yes`
  - Lock the preserved external contract and browser invariants.
  - Handoff artifact: a compact invariant list that can be reused verbatim by later milestone docs.
  - Keep centralized with the lead engineer: final wording for public contract boundaries.
- Task 0.1.2 `delegable: yes`, `parallelizable: yes`
  - Define runner modes `legacy`, `learned`, and `compare` as planning-time execution modes.
  - Handoff artifact: a mode matrix showing intent, allowed environments, and rollback behavior.
  - Keep centralized with the lead engineer: any policy that would widen the public runtime contract.
  - Lead-owned clarification: `compare` remains available after rollout as a
    stable operator and evaluation mode.

### Slice 0.2: ML Workspace Scaffolding
- `subagent-friendly: yes`
- Prerequisite: compatibility-shell assumptions are locked
- Owned scope: directories, naming, and versioning for generated ML artifacts
- Required inputs: roadmap phases, data artifact types, bundle layout concepts from seeded docs
- Required outputs: workspace conventions that later milestones can target consistently
- Merge point back to the lead integrator: one canonical workspace layout and artifact naming convention
- Validation responsibility: lead integrator checks for alignment with the seeded `tmp/recognition-ml/` workspace shape

Tasks:
- Task 0.2.1 `delegable: yes`, `parallelizable: yes`
  - Define artifact locations, naming, and versioning conventions.
  - Handoff artifact: a path map for manifests, checkpoints, exports, embeddings, and reports.
  - Keep centralized with the lead engineer: whether any future relocation of generated outputs is allowed.

### Slice 0.3: Evaluation And Report Scaffolding
- `subagent-friendly: yes`
- Prerequisite: contract language and workspace layout are locked
- Owned scope: how future milestone reports are written, stored, and verified
- Required inputs: seeded `evaluation.md` gates and reporting format, runtime-integration expectations
- Required outputs: report template, milestone closeout template, and manifest-hash policy
- Merge point back to the lead integrator: one report schema and one closeout format for all later milestones
- Validation responsibility: lead integrator ensures the report scaffolding can express all seeded gates without ambiguity

Tasks:
- Task 0.3.1 `delegable: yes`, `parallelizable: yes`
  - Define the report schema and manifest-hash requirements.
  - Handoff artifact: a report field list that includes model version, dataset hash, split hash, calibration version, metric tables, and latency tables.
  - Keep centralized with the lead engineer: the canonical names of report sections and hashes.
- Task 0.3.2 `delegable: yes`, `parallelizable: yes`
  - Draft the milestone closeout structure and evaluation-report template.
  - Handoff artifact: a closeout checklist that later milestones can fill in without revisiting the structure.
  - Keep centralized with the lead engineer: any language that would imply Milestone 0 changed runtime behavior.

## Expected Artifacts And Deliverables
- `docs/planning/recognition-ml/execution/README.md`
- `docs/planning/recognition-ml/execution/milestones.yaml`
- `docs/planning/recognition-ml/execution/templates/*.md`
- `docs/planning/recognition-ml/execution/M0-contract-and-scaffolding.md`
- `docs/planning/recognition-ml/execution/M1-data-pipeline-and-curation.md`

## Acceptance Criteria
- The milestone doc is executable by a later implementer without reopening milestone intent
- The compatibility shell is clearly limited to planning and contract preservation
- The document explicitly states which parts can be delegated to subagents and which must stay centralized
- The document preserves the current runtime and browser invariants exactly

## Test And Evaluation Requirements
- Cross-check the language against:
  - `docs/planning/recognition-ml/roadmap.md`
  - `docs/planning/recognition-ml/runtime-integration.md`
  - `docs/planning/recognition-ml/evaluation.md`
- Verify the doc does not introduce any implementation commitment for the learned model stack
- Verify all public invariants are stated with the same meaning as the seeded docs

## Rollback Or Fallback Plan
- If the plan package later conflicts with seeded docs, the fallback is to revise only the execution docs and leave the current control matcher untouched.
- If any runner-mode wording is too broad, narrow it back to compatibility-shell language rather than implying implementation work.

## Risks And Stop-And-Replan Triggers
- Risk: planning drifts from execution sequencing into implementation design.
- Risk: the compatibility shell is described in a way that suggests the current browser contract will change.
- Stop and replan if:
  - any section implies Milestone 0 changes runtime behavior
  - any section weakens the current explicit confirmation boundary
  - any section omits the current Rust matcher fallback role

## Parallelization Plan
- Draft slices 0.1, 0.2, and 0.3 in parallel where possible.
- Use one subagent for compatibility-shell wording, one for workspace scaffolding, and one for reporting scaffolding.
- Reconcile the final wording centrally before Milestone 1 begins.

## Subagent Delegation Guidance
- Use subagents aggressively for drafting and consistency checks because this milestone is doc-heavy rather than implementation-heavy.
- Keep the lead integrator responsible for:
  - final contract language
  - exact invariant preservation language
  - final naming of milestones, slices, and tasks
  - reconciliation with seeded roadmap and evaluation wording
- When feasible, keep explicit subagent language in the doc itself for later milestones, so future implementers can reuse the same execution pattern.
