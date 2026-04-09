# Milestone 2: Anatomy-First Per-Card Metadata Extraction And Lookup

## Goal
Define the execution plan for the anatomy-first recognizer that operates on
already-card inputs such as catalog-linked reference images and later
rectified card crops. This milestone is about extracting the stable parts of a
Magic card, normalizing that metadata, and using it to look up Oracle cards.
It is intentionally sequenced before scene and photo handling so the identity
layer does not collapse back into whole-image corpus matching.

## Execution State
- `status`: in_progress
- `gate_status`: in_progress
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: layout-family coverage and OCR robustness are still too narrow for milestone acceptance
- `next_checkpoint`: harden `single_face_physical` extraction on a larger Tier A slice, then promote metadata indexing and auxiliary-signal reporting
- `progress_note`: This is the single active execution milestone under the explicit M1 bootstrap concession. A working anatomy-first prototype exists for `single_face_physical` / `normal` on Tier A inputs, but the milestone is still open because the identity layer is not yet broad or robust enough to serve as the stable base for scene and photo handling.

## Current Execution Note
The current execution path for this milestone starts from Tier A
catalog-linked images and later Tier C synthetic children. This is an explicit
bootstrap concession while the real photo corpus grows. It is valid for
standing up the identity layer and evaluating anatomy-first lookup behavior,
but it does not close the seeded Gate 2 by itself because scene and photo
handling remain in Milestone 3.

## Exit Gate
This milestone is complete only when the anatomy-first recognizer plan is
detailed enough that an implementation team can keep moving without reopening
architecture questions, and when the plan makes it explicit that:

- the recognizer identifies cards from extracted metadata and card structure,
  not from memorizing every card image
- whole-image corpus matching is comparison-only control logic
- support expands by physical layout family, starting with
  `single_face_physical`
- this milestone prepares the identity-layer portion of Gate 2, but full Gate
  2 admission stays in Milestone 3 once scene and photo handling are added

## Dependencies On Earlier Milestones
- Milestone 0 must define the compatibility shell, execution package
  conventions, and subagent workflow.
- Milestone 1 must define dataset schemas, derived labels, layout-family
  inventory, bootstrap ingestion, and leakage policy.
- The seeded architecture decisions must remain locked:
  - Oracle-first recognition
  - OCR and structure outrank artwork for identity
  - the current single-card seam is a compatibility adapter, not the model
    design center

## In-Scope Work
- Plan the first supported physical layout families for anatomy-first
  extraction, starting with `single_face_physical` on already-card inputs.
- Plan OCR region extraction, normalization, and field-level confidence.
- Plan metadata indexing, candidate prefiltering, and Oracle lookup over the
  catalog-derived label corpus.
- Plan supporting non-art visual features and auxiliary attribute signals that
  help ranking without becoming the primary identity path.
- Define the artifacts, evaluation inputs, and handoff points required to
  implement the stack later.

## Explicit Non-Goals
- No detector, tracker, or scene-rectification implementation in this
  milestone.
- No assumption that the model knows every card image verbatim.
- No print-ranker work.
- No browser or API contract changes.
- No Core ML export or serving-runner work yet.

## Preserved Product And Runtime Invariants
- The current public recognition envelope stays stable: `match|no_match`,
  `oracle_card_id`, `name`, `confidence`, `failure_reason`, and `message`.
- The current visible failure reasons remain the only user-facing taxonomy for
  this milestone.
- The browser flow remains trust-preserving: staged photo, explicit
  recognition, explicit print confirmation.
- The current single-card runtime seam stays a compatibility adapter over the
  broader architecture.
- The current Rust matcher remains available as the control and fallback path
  until the later native learned runner is ready.
- Bootstrap evaluation on catalog-linked images stays explicitly separate from
  later real-photo launch evidence.

## Slice Breakdown

### Slice 2.1: Layout-Family Region Templates
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 layout-family inventory and derived-label rules.
- Owned scope: supported physical families, per-family stable regions, and
  fail-closed routing for unsupported layouts.
- Required inputs: raw layout values, layout-family map, OCR target fields, and
  supported-family policy.
- Required outputs: per-family region-template spec, routing rules, and
  unsupported-layout handling notes.
- Merge point back to the lead integrator: one versioned region-template and
  layout-support policy.
- Validation responsibility: the lead integrator confirms the supported-family
  list stays explicit and fail-closed.

#### Tasks
- Define the first supported physical families, starting with
  `single_face_physical`.
- Define the stable card regions used for title, mana cost, type line,
  collector strip, and any auxiliary text fields.
- Define how unsupported or ambiguous layouts fail closed instead of being
  silently coerced into supported ones.
- Define the versioning rules for region-template updates.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: layout-family-region-template-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: supported-family list and fail-closed policy`

### Slice 2.2: OCR Extraction And Normalization
- `subagent-friendly: yes`
- Prerequisites: region-template contract from Slice 2.1 and OCR target fields
  from Milestone 1.
- Owned scope: OCR engine strategy, field extraction, normalization, and
  confidence handling for anatomy regions.
- Required inputs: region templates, target text fields, OCR ground truth, and
  bootstrap evaluation data.
- Required outputs: OCR integration plan, normalization rules, and field-level
  confidence contract.
- Merge point back to the lead integrator: one OCR contract that candidate
  lookup can consume consistently.
- Validation responsibility: the lead integrator confirms OCR remains primary
  identity evidence when readable.

#### Tasks
- Define the bootstrap OCR path over already-card inputs and the later native
  OCR handoff path.
- Define how title, mana cost, type line, and collector strip are extracted and
  normalized.
- Define field-level confidence and fallback behavior when OCR is weak or
  absent.
- Define how OCR artifacts are logged for evaluation without leaking into the
  user-facing response shape.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: ocr-extraction-and-normalization-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: OCR priority ordering and normalization rules`

### Slice 2.3: Metadata Index And Candidate Lookup
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 derived-label corpus and OCR contract from Slice
  2.2.
- Owned scope: metadata indexing, candidate prefiltering, and Oracle lookup
  behavior over the full catalog-derived label set.
- Required inputs: derived labels, layout-family metadata, OCR outputs, and
  Oracle/print relationships.
- Required outputs: metadata-index build plan, lookup contract, and candidate
  prefilter policy.
- Merge point back to the lead integrator: one metadata-first lookup
  specification that does not depend on memorized card imagery.
- Validation responsibility: the lead integrator confirms Oracle-level lookup
  semantics stay primary and print-level disambiguation remains out of scope.

#### Tasks
- Define the metadata index keyed by title, mana cost, type line, collector
  strip, and auxiliary attributes.
- Define candidate prefiltering by layout family and coarse attributes before
  any supporting visual signals are applied.
- Define the lookup contract and top-k candidate handoff to downstream ranking.
- Define the explicit role of the whole-image matcher as a comparison-only
  control baseline.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: metadata-index-and-lookup-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: Oracle-first semantics and control-baseline wording`

### Slice 2.4: Supporting Visual Features And Attribute Heads
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 label vocabularies and metadata lookup contract
  from Slice 2.3.
- Owned scope: non-art visual inputs, auxiliary attribute signals, and
  art-invariance rules that support lookup without becoming the primary
  identity mechanism.
- Required inputs: rectified or reference card images, non-art region
  definitions, label vocabularies, and bootstrap evaluation outputs.
- Required outputs: supporting-feature plan, auxiliary-attribute spec, and
  ablation-reporting requirements.
- Merge point back to the lead integrator: one supporting-feature contract that
  can help ranking while keeping OCR and structure primary.
- Validation responsibility: the lead integrator confirms the plan does not let
  art or whole-image similarity dominate identity.

#### Tasks
- Define non-art visual inputs and explicitly excluded or down-weighted regions.
- Define auxiliary attribute heads such as `color_identity`, `top_level_type`,
  `layout`, and `layout_family`.
- Define art-masked and art-blurred ablations for promotion decisions.
- Define when supporting visual features are allowed to narrow or rerank
  candidates and when they must not override contradictory metadata.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: supporting-visual-features-and-attribute-heads-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: art-invariance guardrails and override rules`

## Expected Artifacts And Deliverables
- Anatomy-first recognizer implementation brief for already-card inputs.
- Layout-family region-template specification.
- OCR extraction and normalization specification.
- Metadata index and candidate-lookup specification.
- Supporting visual feature and auxiliary-attribute specification.

## Acceptance Criteria
- The milestone doc is sufficient for implementation without reopening
  architecture questions.
- The plan explicitly says the identity layer is anatomy-first and
  metadata-first, not corpus-match-first.
- The plan explicitly states that the whole-image matcher is control-only.
- The plan expands support by physical layout family and keeps unsupported
  families fail-closed.
- The plan explicitly states which parts can be delegated to subagents and
  which must be reconciled centrally.

## Test And Evaluation Requirements
- The plan must reference the seeded OCR and Oracle-ranking portions of
  `docs/planning/recognition-ml/evaluation.md`.
- Bootstrap evaluation on Tier A and Tier C inputs must be reported separately
  from later real-photo launch evidence.
- Identity-layer promotion checks prepared in this milestone:
  - OCR title exact-match rate >= `88%`
  - `oracle_seen_print` top-5 >= `97%`
  - art-masked top-1 drop <= `3` points in early ablation
- The plan must state explicitly that full Gate 2 admission occurs in
  Milestone 3 after scene and photo handling are integrated.
- The plan must preserve the existing browser proof and smoke checks as
  compatibility tests.

## Rollback Or Fallback Plan
- If anatomy-first lookup quality is weak, keep the pipeline conservative and
  reject rather than guessing.
- If OCR quality is not yet strong enough, keep candidate prefiltering broad and
  improve extraction before leaning on supporting visual signals.
- If supporting visual features appear to dominate metadata, keep them auxiliary
  and preserve the control matcher as comparison-only evidence.

## Risks And Stop-And-Replan Triggers
- The work may drift back into whole-image corpus matching instead of card-part
  understanding.
- OCR quality may be too brittle on some layouts to support narrow candidate
  lookup.
- The supported layout-family surface may sprawl without clear fail-closed
  boundaries.
- Stop and replan if a proposed lookup path depends on knowing every card image,
  weakens Oracle-first semantics, or silently broadens unsupported layouts.

## Parallelization Plan
- This milestone is intended for parallel drafting across the four slices once
  Milestone 1 outputs are fixed.
- Region-template planning and OCR planning can proceed in parallel.
- Metadata indexing and supporting-feature planning can proceed in parallel once
  OCR and derived-label assumptions are frozen.
- The lead integrator must reconcile the final identity-layer wording, control
  baseline language, and compatibility boundaries before this milestone is
  considered complete.

## Subagent Delegation Guidance
- Use subagents for isolated slice drafting whenever the slice does not require
  the final wording from another slice.
- Keep the lead integrator responsible for final Oracle-first language,
  metadata-first identity rules, art-invariance guardrails, and any sentence
  that affects the user-visible failure behavior.
- When subagents are used, they should return a handoff artifact for each
  slice, not a merged milestone doc.
