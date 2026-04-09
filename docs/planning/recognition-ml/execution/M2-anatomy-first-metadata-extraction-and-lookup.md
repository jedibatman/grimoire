# Milestone 2: Geometry-First Card-Part Localization And Lookup Preparation

## Goal
Define the execution plan for the geometry-first recognizer that operates on
already-card inputs such as catalog-linked reference images and later
rectified card crops. This milestone is about localizing the stable parts of a
Magic card cleanly before OCR or lookup is trusted. It is intentionally
sequenced before scene and photo handling so the identity layer does not
collapse back into whole-image corpus matching or rough percentage-based crop
templates.

## Execution State
- `status`: in_progress
- `gate_status`: in_progress
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: clean card-part localization is not yet implemented for the active recent-format cohort, so OCR and lookup remain downstream work rather than milestone evidence
- `next_checkpoint`: tighten the remaining geometry issues on the active recent-format cohort, especially compact `mana_cost` localization and vertical band height for title and type line, then rerun the cohort-level quality gate before reintroducing OCR
- `progress_note`: This is the single active execution milestone under the explicit M1 bootstrap concession. The prior OCR-first prototype remains a control and diagnostic path only. The active cohort is now concretely `m15_frame` / `single_face_physical` / `normal`, and the repo can prepare normalized images, detect bounded landmarks, emit localized card-part crops, and evaluate region quality across a larger recent-format sample. Ordering is currently stable across the 23-card cohort; the remaining work is mostly compaction of `mana_cost` and vertical tightening of title and type-line bands before OCR is reintroduced.

## Current Execution Note
The current execution path for this milestone starts from Tier A
catalog-linked images and later Tier C synthetic children. This is an explicit
bootstrap concession while the real photo corpus grows. It is valid for
standing up geometry-first part localization on normalized card images, but it
does not close the seeded Gate 2 by itself because scene and photo handling
remain in Milestone 3 and OCR is intentionally downstream of localization.

At the current checkpoint, execution has moved past pure planning and into
active cohort preparation: recent `m15_frame` `single_face_physical` /
`normal` reference images can now be normalized, landmarked inside bounded
search windows, and emitted as localized artifact bundles for title, mana
cost, type line, and lower metadata inspection. Metadata lookup and supporting
visual signals remain downstream slices and are not considered active
implementation work again until the localized-part contract is stable across a
larger recent-format sample. The first larger `m15_frame` evaluation now shows
stable part ordering across `23` localized cards, which is enough to keep
moving on the geometry layer without reopening the milestone direction. The
main unresolved geometry work is now compacting `mana_cost` and further
tightening the vertical bounds for the title and type-line bands.

## Exit Gate
This milestone is complete only when the anatomy-first recognizer plan is
detailed enough that an implementation team can keep moving without reopening
architecture questions, and when the plan makes it explicit that:

- the recognizer identifies cards from localized card parts and later extracted
  metadata, not from memorizing every card image
- whole-image corpus matching is comparison-only control logic
- support expands by physical layout family and release cohort, starting with
  recent `single_face_physical`
- this milestone prepares the identity-layer portion of Gate 2, but full Gate
  2 admission stays in Milestone 3 once scene and photo handling are added

## Dependencies On Earlier Milestones
- Milestone 0 must define the compatibility shell, execution package
  conventions, and subagent workflow.
- Milestone 1 must define dataset schemas, derived labels, layout-family
  inventory, bootstrap ingestion, and leakage policy.
- The seeded architecture decisions must remain locked:
  - Oracle-first recognition
  - geometry and structure come before OCR for the active release cohort
  - the current single-card seam is a compatibility adapter, not the model
    design center

## In-Scope Work
- Plan the first supported physical layout families for geometry-first
  extraction, starting with recent `single_face_physical` on already-card
  inputs.
- Treat normal-frame cards as the canonical landmark-learning cohort for that
  family, and defer extended-art handling until the normal-frame geometry is
  stable enough to project onto partially hidden frame variants.
- Plan release-date-scoped cohorts that work newest-first and expand backward.
- Plan geometry-first part localization, landmarking, and region-quality
  evaluation before OCR is reintroduced.
- Plan the downstream OCR, metadata indexing, candidate prefiltering, and
  Oracle lookup contracts over the catalog-derived label corpus.
- Plan supporting non-art visual features and auxiliary attribute signals that
  help ranking without becoming the primary identity path.
- Define the artifacts, evaluation inputs, and handoff points required to
  implement the stack later.

## Explicit Non-Goals
- No detector, tracker, or scene-rectification implementation in this
  milestone.
- No assumption that the model knows every card image verbatim.
- No attempt to learn geometry primarily from extended-art variants whose
  visible frame landmarks are intentionally suppressed.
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

### Slice 2.1: Recent-Format Scope And Layout Contracts
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 layout-family inventory and derived-label rules.
- Owned scope: supported release cohorts, supported physical families, and
  fail-closed routing for unsupported layouts or older frame eras.
- Required inputs: raw layout values, layout-family map, local release dates,
  and supported-family policy.
- Required outputs: active release-cohort definition, per-family localization
  contract, and unsupported-layout handling notes.
- Merge point back to the lead integrator: one versioned region-template and
  layout-support policy.
- Validation responsibility: the lead integrator confirms the supported-family
  list stays explicit and fail-closed.

#### Tasks
- Define the first supported physical families and release cohorts, starting
  with recent `single_face_physical`.
- Define normal-frame cards as the canonical geometry source for the active
  family and document how later extended-art variants inherit that geometry
  rather than redefining it.
- Define the stable card parts that must be localized cleanly before OCR is
  attempted.
- Define how unsupported or ambiguous layouts fail closed instead of being
  silently coerced into supported ones.
- Define the versioning rules for localization-contract updates.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: layout-family-region-template-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: supported-family list and fail-closed policy`

### Slice 2.2: Geometry-First Card-Part Localization
- `subagent-friendly: yes`
- Prerequisites: release-cohort contract from Slice 2.1 and annotation targets
  from Milestone 1.
- Owned scope: frame landmarks, part localization, region geometry, and
  localization-quality evaluation for anatomy regions.
- Required inputs: localized-part targets, OCR-region polygons as geometric
  supervision, and bootstrap evaluation data.
- Required outputs: part-localization contract, landmark rules, and
  localization-quality metrics.
- Merge point back to the lead integrator: one geometry-first contract that
  downstream OCR and lookup can consume consistently.
- Validation responsibility: the lead integrator confirms localized card parts
  are clean enough before OCR is reintroduced.

#### Tasks
- Define how title, mana cost, type line, and bottom metadata regions are
  localized geometrically on the active release cohort.
- Define the landmark or geometry signals that anchor those parts without
  relying on rough percentage crops.
- Define localization-quality metrics and artifact logging for evaluation.
- Define the gate that must pass before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: part-localization-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: active release cohort and localization gate`

### Slice 2.3: Metadata Index And Candidate Lookup
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 derived-label corpus and localized-part contract
  from Slice 2.2.
- Owned scope: metadata indexing, candidate prefiltering, and Oracle lookup
  behavior over the full catalog-derived label set.
- Required inputs: derived labels, layout-family metadata, localized-part
  outputs, and Oracle/print relationships.
- Required outputs: metadata-index build plan, lookup contract, and candidate
  prefilter policy.
- Merge point back to the lead integrator: one metadata-first lookup
  specification that does not depend on memorized card imagery.
- Validation responsibility: the lead integrator confirms Oracle-level lookup
  semantics stay primary and print-level disambiguation remains out of scope.

#### Tasks
- Define the metadata index keyed by the localized parts once OCR and other
  downstream readers are ready.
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
- Geometry-first part-localization implementation brief for already-card inputs.
- Release-cohort and layout-contract specification.
- Card-part localization and region-quality specification.
- Downstream metadata index and candidate-lookup specification.
- Supporting visual feature and auxiliary-attribute specification.

## Acceptance Criteria
- The milestone doc is sufficient for implementation without reopening
  architecture questions.
- The plan explicitly says the identity layer is geometry-first first and
  metadata-first later, not corpus-match-first.
- The plan explicitly states that the whole-image matcher is control-only.
- The plan expands support by physical layout family and release cohort and
  keeps unsupported families fail-closed.
- The plan explicitly states which parts can be delegated to subagents and
  which must be reconciled centrally.

## Test And Evaluation Requirements
- The plan must reference the seeded part-localization, OCR, and Oracle-ranking
  portions of `docs/planning/recognition-ml/evaluation.md`.
- Bootstrap evaluation on Tier A and Tier C inputs must be reported separately
  from later real-photo launch evidence.
- Identity-layer promotion checks prepared in this milestone:
  - active-cohort card-part localization gate passes
  - OCR title exact-match rate >= `88%` after localized-part gating
  - `oracle_seen_print` top-5 >= `97%`
- The plan must state explicitly that full Gate 2 admission occurs in
  Milestone 3 after scene and photo handling are integrated.
- The plan must preserve the existing browser proof and smoke checks as
  compatibility tests.

## Rollback Or Fallback Plan
- If geometry-first localization quality is weak, keep the pipeline
  conservative and do not promote OCR or lookup as milestone evidence.
- If OCR quality is not yet strong enough after localization stabilizes, keep
  candidate prefiltering broad and improve extraction before leaning on
  supporting visual signals.
- If supporting visual features appear to dominate metadata, keep them auxiliary
  and preserve the control matcher as comparison-only evidence.

## Risks And Stop-And-Replan Triggers
- The work may drift back into whole-image corpus matching instead of card-part
  understanding.
- Part localization may be too brittle across release eras if recent and old
  frames are mixed too early.
- The supported layout-family surface may sprawl without clear fail-closed
  boundaries.
- Stop and replan if a proposed lookup path depends on knowing every card image,
  weakens geometry-first semantics, or silently broadens unsupported layouts.

## Parallelization Plan
- This milestone is intended for parallel drafting across the four slices once
  Milestone 1 outputs are fixed.
- Release-cohort planning and geometry planning can proceed in parallel.
- Metadata indexing and supporting-feature planning can proceed in parallel once
  localized-part and derived-label assumptions are frozen.
- The lead integrator must reconcile the final identity-layer wording, control
  baseline language, and compatibility boundaries before this milestone is
  considered complete.

## Subagent Delegation Guidance
- Use subagents for isolated slice drafting whenever the slice does not require
  the final wording from another slice.
- Keep the lead integrator responsible for final geometry-first and Oracle-first
  language, downstream metadata rules, art-invariance guardrails, and any
  sentence that affects the user-visible failure behavior.
- When subagents are used, they should return a handoff artifact for each
  slice, not a merged milestone doc.
