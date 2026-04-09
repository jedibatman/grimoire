# Recognition ML Execution Package

This directory is the execution-plan package for the learned MTG recognition
program. It is planning-only. It does not implement the model stack.

Use this package to execute the roadmap milestone by milestone, with hard gates
between milestones and no overlap between milestone scopes unless the milestone
doc explicitly allows it.

## How To Use This Package

1. Start with `milestones.yaml` to see the canonical milestone order, gate
   names, dependencies, and slice ownership.
2. Use the milestone template when drafting a milestone doc.
3. Use the slice and task templates to keep delegation, handoff, and validation
   language consistent.
4. Close each milestone before starting the next one. A milestone is not
   complete until its gate is met and the closeout doc is filled in.

## Progress Tracking

Progress tracking is part of the execution package, not a separate artifact.

Use these sources together:

- `milestones.yaml` is the machine-readable source of truth for milestone and
  slice status.
- each milestone doc should include an `Execution State` section near the top
  with current status, gate status, blockers, and next checkpoint.
- the closeout template records the terminal evidence when a milestone is
  actually complete.

Status values should stay simple and explicit:

- `planned`
- `in_progress`
- `blocked`
- `completed`
- `deferred`

Gate status values should stay explicit too:

- `not_started`
- `in_progress`
- `not_met`
- `met`

Update the milestone doc and `milestones.yaml` together whenever milestone or
slice state changes. Do not bury the current state only in commentary, commit
messages, or ad hoc notes.

Only one milestone should be marked `in_progress` at a time.

If an earlier milestone still has an unmet gate but an explicit bootstrap or
concession path allows downstream work to continue, mark the earlier milestone
`blocked` with `gate_status: not_met`, document the blocker and re-entry
condition, and keep only the currently executing downstream milestone marked
`in_progress`.

## Subagent Guidance

This package is designed to be drafted and executed with subagents when that is
safe and non-conflicting.

During document creation:

- Use subagents for independent milestone groups and shared artifact drafting
  where dependencies allow.
- Keep the lead planner responsible for synthesis, terminology normalization,
  gate wording, and conflict resolution across documents.

Within milestone execution docs:

- Mark slices and tasks as subagent-friendly when they can be delegated without
  losing ownership clarity.
- Include the handoff artifact, merge point, and validation responsibility for
  every delegated slice or task.
- Keep any cross-slice contract decisions centralized with the lead integrator.

When in doubt, favor explicit subagent language in the document. If a slice or
task can be delegated cleanly, say so directly. If it cannot, say why it must
stay centralized.

## Shared Rules

- Preserve the current external recognition boundary:
  - `match` / `no_match`
  - existing failure reasons
  - explicit print confirmation
  - current health probe semantics
- Preserve the current Rust matcher as the control and fallback path until the
  learned macOS runner is proven and admitted through Milestone 5.
- Keep the learned system local-first, Oracle-first, and milestone-gated.
- Keep the execution docs specific enough that a separate implementer can start
  work without reopening product decisions.

## Canonical Sources

The execution docs must stay aligned to these seeded planning files:

- `docs/planning/recognition-ml/roadmap.md`
- `docs/planning/recognition-ml/evaluation.md`
- `docs/planning/recognition-ml/architecture.md`
- `docs/planning/recognition-ml/data-and-labels.md`
- `docs/planning/recognition-ml/runtime-integration.md`

## Milestone Order

1. Contract and scaffolding
2. Data pipeline and curation
3. Anatomy-first metadata extraction and lookup
4. Scene detector, tracker, rectifier, and layout routing
5. Calibration, fusion, and rejection
6. Native macOS runner and integration
7. Print-ranker follow-up
8. Segmentation research

Milestones are sequential. Slices inside a milestone may run in parallel only
after prerequisites are satisfied and only when the milestone doc marks them
subagent-friendly.

The current execution focus after Milestone 1 is Milestone 2 over already-card
inputs such as catalog-linked reference images and later rectified card crops.
Scene and photo handling stay behind Milestone 2 so the identity layer is built
around card anatomy and metadata extraction instead of whole-image corpus
matching.
