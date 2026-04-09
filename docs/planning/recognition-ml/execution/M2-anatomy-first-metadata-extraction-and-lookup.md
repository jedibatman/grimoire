# Milestone 2: Geometry-First Card-Part Localization And Lookup Preparation

## Goal
Define and execute the geometry-first anatomy layer for already-card inputs.
Milestone 2 is organized around the top-level Scryfall `layout` values, not
around downstream card-type distinctions. Only one top-level layout slice may
be active for implementation and gating at a time.

## Execution State
- `status`: in_progress
- `gate_status`: in_progress
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: remaining top-level layout slices are still planned, so the
  milestone stays active even though the `normal` slice has cleared its
  current geometry checkpoint and the `saga` slice has now reached an initial
  geometry checkpoint
- `next_checkpoint`: decide whether the current canonical raw-`saga` slice is
  stable enough to mark completed and then activate `transform` as the next
  top-level layout slice
- `progress_note`: Milestone 2 is now explicitly organized around top-level
  Scryfall layouts plus one slice per layout. Only one layout slice may be
  `in_progress` at a time. The recent plain-frame `normal` slice now has a
  stable geometry checkpoint on a 23-card canonical sample with zero flagged
  artifact results across `title`, `mana_cost`, `type_line`, `text_box`, and
  `lower_metadata`. The active `saga` slice is now constrained to raw
  `layout = "saga"` plus canonical expansion-frame cards from the recent M15
  era, and its first 20-card checkpoint currently clears ordering and
  tightening with zero flagged artifact results across `title`, `mana_cost`,
  `chapter_marker_gutter`, `text_box`, `type_line`, and `lower_metadata`.
  `full_art`, `borderless`, comic-panel treatments, and non-raw Saga pockets
  in `normal` or `transform` stay out of scope for this first `saga` pass.
  Type-based secondary looks within `normal` are downstream anatomy
  refinements, not separate milestone slices.

## Current Execution Note
This milestone starts from Tier A catalog-linked images and later Tier C
synthetic children as an explicit bootstrap concession while the real photo
corpus grows. That is valid for building geometry on normalized card images,
but it does not close the seeded Gate 2 by itself because scene and photo
handling remain in Milestone 3 and OCR is intentionally downstream of
localization.

Raw source layout values remain preserved for provenance, and the Milestone 2
slice structure now follows the top-level Scryfall layout taxonomy. If later
execution needs a second pass within a layout, such as using the extracted type
line from a `normal` card to decide whether to look for a power/toughness box,
that second pass stays inside the `normal` slice instead of becoming a new
top-level layout.

## Exit Gate
This milestone is complete only when the anatomy-first recognizer plan is
detailed enough that an implementation team can keep moving without reopening
architecture questions, and when the plan makes it explicit that:

- the recognizer identifies cards from localized card parts and later extracted
  metadata, not from memorizing every card image
- whole-image corpus matching is comparison-only control logic
- every supported top-level Scryfall layout has an explicit localization slice
- support expands one top-level layout slice at a time
- card type is a downstream discriminator within a layout when needed, not a
  replacement for the top-level layout taxonomy
- this milestone prepares the identity-layer portion of Gate 2, but full Gate
  2 admission stays in Milestone 3 once scene and photo handling are added

## Dependencies On Earlier Milestones
- Milestone 0 must define the compatibility shell, execution package
  conventions, and subagent workflow.
- Milestone 1 must define dataset schemas, derived labels, layout-family
  inventory, bootstrap ingestion, and leakage policy.
- The seeded architecture decisions must remain locked:
  - Oracle-first recognition
  - geometry and structure come before OCR for the active layout slice
  - the current single-card seam is a compatibility adapter, not the model
    design center

## In-Scope Work
- Define a localization slice for each top-level Scryfall layout the recognizer
  intends to support.
- Activate one top-level layout slice at a time, newest-first.
- Start with recent fully framed `normal` cards.
- Defer extended-art handling until framed geometry is stable enough to project
  onto partially hidden frame variants.
- Preserve raw source layout values for provenance and use them as the primary
  layout taxonomy for this milestone.
- Plan geometry-first part localization, landmarking, and region-quality
  evaluation before OCR is reintroduced.
- Plan the downstream OCR, metadata indexing, candidate prefiltering, and
  Oracle lookup contracts over the catalog-derived label corpus.
- Plan supporting non-art visual features and auxiliary attribute signals that
  help ranking without becoming the primary identity path.

## Explicit Non-Goals
- No detector, tracker, or scene-rectification implementation in this
  milestone.
- No assumption that the model knows every card image verbatim.
- No attempt to treat card type as the primary layout taxonomy.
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

### Slice 2.1: Top-Level Layout Registry And Routing Contracts
- `status`: completed
- `subagent-friendly: yes`
- Prerequisites: Milestone 1 layout-family inventory and derived-label rules.
- Owned scope: top-level layout registry, rollout order, release-cohort policy,
  and fail-closed routing.
- Required inputs: raw layout values, frame-treatment data, local release
  dates, and supported-family policy.
- Required outputs: top-level layout registry, rollout order, and unsupported
  layout handling notes.
- Merge point back to the lead integrator: one versioned top-level layout
  registry and routing contract.
- Validation responsibility: the lead integrator confirms every supported
  top-level layout is explicit and that only one layout slice is active at a
  time.

#### Tasks
- Define the top-level Scryfall layouts that the recognizer intends to support.
- Define the rollout order, newest-first, one top-level layout slice at a
  time.
- Define how unsupported or ambiguous layouts fail closed instead of being
  silently coerced into supported ones.
- Define the versioning rules for top-level layout definitions.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: top-level-layout-registry-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: top-level layout ids, rollout order, and fail-closed policy`

### Slice 2.2: `normal`
- `status`: completed
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry.
- Owned scope: geometry-first localization for framed recent `normal` cards on
  already-card inputs.
- Required inputs: fully framed recent `normal` cohort, landmark targets, and
  bootstrap evaluation artifacts.
- Required outputs: executable part-localization contract and geometry-quality
  gate for `normal`.
- Merge point back to the lead integrator: one stable `normal` localizer
  contract.
- Validation responsibility: the lead integrator confirms the localized parts
  are clean enough before OCR is reintroduced for this layout.

#### Tasks
- Define and implement the baseline `normal` geometry for title, mana, type
  line, text box, lower metadata, and any other stable shared regions.
- Anchor those regions on frame and panel shapes, not on OCR or loose text
- pixels.
- Define when a second type-conditioned look inside `normal` is allowed, such
  as checking for a power/toughness box only after type extraction indicates a
  creature.
- Define localization-quality metrics and artifact logging for this layout.
- Define the gate that `normal` must pass before OCR is reintroduced for this
  layout.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: normal-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: active layout gate and geometry contract`

Current checkpoint:
- plain framed `normal` only: `full_art`, `borderless`, `showcase`, and other
  special-frame treatments are excluded from the active cohort
- current artifact gate: `23/23` ordering passes and `0` flagged results on
  the latest canonical sample
- current localized regions: `title`, `mana_cost`, `type_line`, `text_box`,
  and `lower_metadata`

### Slice 2.3: `saga`
- `status`: in_progress
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of Slice
  2.2.
- Owned scope: geometry-first localization for `saga`.
- Required inputs: recent `saga` cohort and top-level layout definition.
- Required outputs: `saga`-specific localization contract and geometry gate.
- Merge point back to the lead integrator: one stable `saga` localizer
  contract.
- Validation responsibility: the lead integrator confirms `saga` geometry is
  never silently routed through `normal`.

#### Tasks
- Define the `saga`-specific title, type, lore/text, chapter-marker, and lower
  metadata geometry.
- Define the per-layout evaluation gate before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: saga-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: activation order and per-layout gate`

Current checkpoint:
- active cohort is raw `layout = "saga"` only, canonical-frame only, and
  bounded to recent expansion-print references rather than promo or special
  treatments
- current localized regions: `title`, `mana_cost`, `chapter_marker_gutter`,
  `text_box`, `type_line`, and `lower_metadata`
- current artifact gate: `20/20` ordering passes and `0` flagged results on
  the first canonical `saga` sample

### Slice 2.4: `adventure`
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of Slice
  2.2.
- Owned scope: geometry-first localization for `adventure`.
- Required inputs: `adventure` cohort and top-level layout definition.
- Required outputs: `adventure`-specific localization contract and geometry
  gate.
- Merge point back to the lead integrator: one stable `adventure` localizer
  contract.
- Validation responsibility: the lead integrator confirms multi-panel geometry
  is explicit and not backported into `normal`.

#### Tasks
- Define panel boundaries and the per-panel title, mana, type, and text
  regions.
- Define the per-layout evaluation gate before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: adventure-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: activation order and panel-boundary semantics`

### Slice 2.5: `split`
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of Slice
  2.2.
- Owned scope: geometry-first localization for `split`.
- Required inputs: `split` cohort and top-level layout definition.
- Required outputs: `split` localization contract and geometry gate.
- Merge point back to the lead integrator: one stable `split` localizer
  contract.
- Validation responsibility: the lead integrator confirms orientation and panel
  order are explicit.

#### Tasks
- Define panel order, orientation handling, and the per-panel title, mana,
  type, and text regions.
- Define the per-layout evaluation gate before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: split-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: activation order and orientation semantics`

### Slice 2.6: `transform`
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of Slice
  2.2.
- Owned scope: geometry-first localization for `transform`.
- Required inputs: `transform` cohort and top-level layout definition.
- Required outputs: `transform` localization contract and geometry gate.
- Merge point back to the lead integrator: one stable `transform` localizer
  contract.
- Validation responsibility: the lead integrator confirms face-aware semantics
  are explicit.

#### Tasks
- Define face-aware title, mana, type, text, and lower metadata geometry.
- Define the per-layout evaluation gate before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: transform-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: activation order and face-aware semantics`

### Slice 2.7: `modal_dfc`
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of Slice
  2.2.
- Owned scope: geometry-first localization for `modal_dfc`.
- Required inputs: `modal_dfc` cohort and top-level layout definition.
- Required outputs: `modal_dfc` localization contract and geometry gate.
- Merge point back to the lead integrator: one stable `modal_dfc` localizer
  contract.
- Validation responsibility: the lead integrator confirms face-aware semantics
  are explicit.

#### Tasks
- Define face-aware title, mana, type, text, and lower metadata geometry.
- Define the per-layout evaluation gate before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: modal-dfc-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: activation order and face-aware semantics`

### Slice 2.8: `meld`
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of Slice
  2.2.
- Owned scope: geometry-first localization for `meld`.
- Required inputs: `meld` cohort and top-level layout definition.
- Required outputs: `meld` localization contract and geometry gate.
- Merge point back to the lead integrator: one stable `meld` localizer
  contract.
- Validation responsibility: the lead integrator confirms meld semantics stay
  explicit and separate.

#### Tasks
- Define part geometry for meld pieces and the resulting combined card where
  relevant.
- Define the per-layout evaluation gate before OCR is reintroduced.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: meld-localization-spec`
- `parallel_with_siblings: no`
- `centralized_with_lead: activation order and meld semantics`

### Slice 2.9: Metadata Index And Candidate Lookup Preparation
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.1 top-level layout registry and completion of at
  least one top-level localizer slice.
- Owned scope: metadata indexing, candidate prefiltering, and Oracle lookup
  behavior over the full catalog-derived label set.
- Required inputs: derived labels, top-level layout ids, localized-part
  outputs, and Oracle/print relationships.
- Required outputs: metadata-index build plan, lookup contract, and candidate
  prefilter policy.
- Merge point back to the lead integrator: one metadata-first lookup
  specification that does not depend on memorized card imagery.
- Validation responsibility: the lead integrator confirms Oracle-level lookup
  semantics stay primary and print-level disambiguation remains out of scope.

#### Tasks
- Define the metadata index keyed by localized parts once OCR and other
  downstream readers are ready.
- Define candidate prefiltering by top-level layout before any supporting
  visual signals are applied.
- Define the lookup contract and top-k candidate handoff to downstream ranking.
- Define the explicit role of the whole-image matcher as a comparison-only
  control baseline.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: metadata-index-and-lookup-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: Oracle-first semantics and control-baseline wording`

### Slice 2.10: Supporting Visual Features And Attribute Heads
- `status`: planned
- `subagent-friendly: yes`
- Prerequisites: Slice 2.9 metadata lookup preparation.
- Owned scope: non-art visual inputs, auxiliary attribute signals, and
  art-invariance rules that support lookup without becoming the primary
  identity mechanism.
- Required inputs: rectified or reference card images, top-level layout
  definitions, non-art region definitions, label vocabularies, and bootstrap
  evaluation outputs.
- Required outputs: supporting-feature plan, auxiliary-attribute spec, and
  ablation-reporting requirements.
- Merge point back to the lead integrator: one supporting-feature contract that
  can help ranking while keeping OCR and structure primary.
- Validation responsibility: the lead integrator confirms the plan does not let
  art or whole-image similarity dominate identity.

#### Tasks
- Define non-art visual inputs and explicitly excluded or down-weighted regions.
- Define auxiliary attribute heads such as `color_identity`, `top_level_type`,
  and layout-family hints.
- Define art-masked and art-blurred ablations for promotion decisions.
- Define when supporting visual features are allowed to narrow or rerank
  candidates and when they must not override contradictory metadata.

Task defaults for every task in this slice unless explicitly overridden:
- `can_delegate_to_subagent: yes`
- `expected_handoff_artifact: supporting-visual-features-and-attribute-heads-spec`
- `parallel_with_siblings: yes`
- `centralized_with_lead: art-invariance guardrails and override rules`

## Expected Artifacts And Deliverables
- Top-level layout registry for each supported Scryfall layout.
- Geometry-first part-localization implementation brief for already-card inputs.
- Per-layout localization and region-quality specifications.
- Downstream metadata index and candidate-lookup specification.
- Supporting visual feature and auxiliary-attribute specification.

## Acceptance Criteria
- The milestone doc is sufficient for implementation without reopening
  architecture questions.
- The plan explicitly says the identity layer is geometry-first first and
  metadata-first later, not corpus-match-first.
- The plan explicitly defines one slice per top-level layout and keeps
  type-derived refinement inside those slices.
- The plan explicitly states that the whole-image matcher is control-only.
- The plan expands support by top-level layout slice and keeps unsupported
  layouts fail-closed.
- The plan explicitly states which parts can be delegated to subagents and
  which must be reconciled centrally.

## Test And Evaluation Requirements
- The plan must reference the seeded part-localization, OCR, and Oracle-ranking
  portions of `docs/planning/recognition-ml/evaluation.md`.
- Bootstrap evaluation on Tier A and Tier C inputs must be reported separately
  from later real-photo launch evidence.
- Identity-layer promotion checks prepared in this milestone:
  - active-layout card-part localization gate passes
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
- If supporting visual features appear to dominate metadata, keep them
  auxiliary and preserve the control matcher as comparison-only evidence.

## Risks And Stop-And-Replan Triggers
- The work may drift back into whole-image corpus matching instead of card-part
  understanding.
- Part localization may be too brittle if multiple top-level layouts are mixed
  into one active slice.
- Frame treatment may get conflated with layout if borderless/full-art inputs
  leak into the canonical framed cohort.
- The supported layout surface may sprawl without clear fail-closed
  boundaries.
- Stop and replan if a proposed lookup path depends on knowing every card
  image, weakens geometry-first semantics, or silently broadens unsupported
  layouts.

## Parallelization Plan
- This milestone is intended for parallel drafting across slices, but only one
  top-level layout implementation slice may be active at a time.
- The top-level layout registry slice can be drafted in parallel with later
  planned slices, but it must be reconciled centrally before any layout slice
  becomes active.
- Planned top-level layout slices may be researched and drafted in parallel by
  subagents as long as the lead integrator keeps only one layout slice
  promoted to active implementation and gating at a time.
- Metadata indexing and supporting-feature planning can proceed in parallel
  once at least one per-layout localization contract is frozen.
- The lead integrator must reconcile the final top-level layout ids, active
  layout order, control-baseline language, and compatibility boundaries before
  this milestone is considered complete.

## Subagent Delegation Guidance
- Use subagents for isolated slice drafting whenever the slice does not require
  the final wording from another slice.
- Keep the lead integrator responsible for final top-level layout ids,
  geometry-first and Oracle-first language, downstream metadata rules,
  art-invariance guardrails, and any sentence that affects the user-visible
  failure behavior.
- When subagents are used, they should return a handoff artifact for each
  slice, not a merged milestone doc.
