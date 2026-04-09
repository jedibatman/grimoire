# Milestone 1: Data Pipeline And Curation

## Goal
Define the data pipeline and curation execution package for the learned recognizer. This milestone turns the seeded dataset plan into an execution-ready package for manifests, labels, annotations, split materialization, and leakage checks, while preserving the current recognition runtime and browser boundaries.

## Execution State
- `status`: blocked
- `gate_status`: not_met
- `last_updated`: 2026-04-09
- `owner`: lead integrator
- `blocked_by`: real Tier B, Tier D, and Tier E corpus growth is still incomplete
- `next_checkpoint`: re-enter M1 when real-capture acquisition and approval work resumes so Gate 1 evidence can be assembled
- `progress_note`: The repo-side M1 plumbing is in place and sufficient to unblock bootstrap-driven M2 work, but M1 itself remains open and blocked because the real approved corpora do not exist at the required scale yet.

## Current Execution Note
The current execution path for this milestone intentionally starts from
catalog-linked Tier A reference images plus Tier C synthetic children. This is
an explicit concession to bootstrap the program before a larger real corpus can
be curated from the operator's own collection. It is valid for standing up the
pipeline and early evaluation, but it does not satisfy Gate 1 by itself and it
does not replace the later Tier B, Tier D, and Tier E corpus work.

## Exit Gate
This milestone is complete when Gate 1 from `docs/planning/recognition-ml/evaluation.md` is encoded exactly and the execution plan for the data layer is ready to execute:
- schemas implemented
- annotation QA flow defined
- at least `1,000` approved Tier B captures
- all benchmark suites materialized, including `oracle_unseen_art` and `scene_video_multicard`

## Dependencies On Earlier Milestones
- Milestone 0 contract and scaffolding
- Seeded dataset and label rules in `docs/planning/recognition-ml/data-and-labels.md`
- Seeded evaluation gates in `docs/planning/recognition-ml/evaluation.md`
- Current catalog data model and local metadata sources

## In-Scope Work
- Define JSONL schema execution work for capture, annotation, derived-label, split, and Oracle-index manifests
- Define the layout inventory and derived-label workflow from local catalog metadata
- Define the annotation workflow and QA rules, including the chosen annotation system
- Define benchmark suite materialization and leakage detection
- Define an explicit Tier A plus Tier C bootstrap path so the program can start
  before a large Tier B corpus exists
- Encode explicit subagent guidance for parallel drafting and later implementation work

## Explicit Non-Goals
- Do not train detectors or recognizers in this milestone
- Do not change the recognition runtime or browser flow
- Do not change the current `match|no_match` envelope
- Do not build the learned serving runner
- Do not relax the current control matcher or its fallback role
- Do not treat Tier A or Tier C bootstrap metrics as a substitute for Gate 1
  real-capture requirements

## Preserved Product And Runtime Invariants
- The current browser workflow remains staged upload -> recognize -> explicit print confirmation or manual fallback
- The current visible failure reasons remain unchanged
- `GET /api/health/recognition` remains the additive operator probe
- The current Rust matcher remains the control and fallback path until Milestone 5 completes
- Dataset curation must not be conflated with temporary retention artifacts
- The training corpus must come from explicit operator curation or explicit consent flows, not from the retention store
- Tier A plus Tier C bootstrap work is allowed, but it must stay explicitly
  separated from launch-gate evidence

## Slice Breakdown

### Slice 1.1: Schema And Manifest Tooling
- `subagent-friendly: yes`
- Prerequisite: Milestone 0 workspace and reporting conventions
- Owned scope: manifest structure, validation, and reproducible materialization for the ML datasets
- Required inputs: seeded schema definitions, local catalog metadata sources, report conventions
- Required outputs: schema validators, manifest-generation plan, and content-hash policy
- Merge point back to the lead integrator: one canonical schema and manifest story for the whole data pipeline
- Validation responsibility: lead integrator verifies the schema plan can express every required dataset tier and evaluation suite

Tasks:
- Task 1.1.1 `delegable: yes`, `parallelizable: yes`
  - Define the JSONL schema implementations for `captures`, `annotations`, `derived_labels`, `splits`, and `oracle_index`.
  - Handoff artifact: a field-by-field schema map with required and optional fields.
  - Keep centralized with the lead engineer: canonical field names and cross-manifest keys.
- Task 1.1.2 `delegable: yes`, `parallelizable: yes`
  - Define manifest validation and hashing rules.
  - Handoff artifact: a validation checklist that can be reused by all later milestone reports.
  - Keep centralized with the lead engineer: the canonical hash inputs and output naming.
- Task 1.1.3 `delegable: yes`, `parallelizable: yes`
  - Define the Tier A bootstrap manifest and reference-image ingestion path.
  - Handoff artifact: a bootstrap ingestion contract that maps local catalog prints to Tier A captures without weakening later real-capture gates.
  - Keep centralized with the lead engineer: the line between bootstrap data and launch-gate evidence.

### Slice 1.2: Layout Inventory And Derived Labels
- `subagent-friendly: yes`
- Prerequisite: schema and manifest conventions are locked
- Owned scope: label derivation from local catalog metadata and the first explicit layout-family mapping
- Required inputs: catalog metadata, layout rules, Oracle and print label sources, seeded layout-family definitions
- Required outputs: label derivation plan, raw-layout inventory plan, layout-family mapping workflow
- Merge point back to the lead integrator: one canonical layout-inventory and derived-label story
- Validation responsibility: lead integrator verifies the plan preserves raw layout visibility and does not silently absorb unsupported layouts

Tasks:
- Task 1.2.1 `delegable: yes`, `parallelizable: yes`
  - Define the layout-family mapping workflow.
  - Handoff artifact: a mapping table from raw layout values to supported families, out-of-scope buckets, and unsupported buckets.
  - Keep centralized with the lead engineer: which raw layout values are initially supported.
- Task 1.2.2 `delegable: yes`, `parallelizable: yes`
  - Define label derivation rules for Oracle IDs, print IDs, color identity, top-level types, and OCR targets.
  - Handoff artifact: a derivation ruleset that can be implemented without re-deciding product semantics.
  - Keep centralized with the lead engineer: the final wording for label provenance and evaluation-only fields.

### Slice 1.3: Annotation Workflow
- `subagent-friendly: yes`
- Prerequisite: schema definitions and layout rules are available
- Owned scope: how real, synthetic, hard-negative, and scene/video samples are annotated and promoted
- Required inputs: dataset-tier definitions, schema fields, QA policy requirements, and annotation tool choice
- Required outputs: annotation workflow plan, QA states, import/export normalization, and reviewer rules
- Merge point back to the lead integrator: one operational annotation process that feeds the manifests cleanly
- Validation responsibility: lead integrator verifies the workflow supports Tier B, Tier D, and Tier E without weakening label quality

Tasks:
- Task 1.3.1 `delegable: yes`, `parallelizable: yes`
  - Define the CVAT import/export normalization plan.
  - Handoff artifact: an annotation translation contract from CVAT to the manifest schemas.
  - Keep centralized with the lead engineer: whether any alternate annotation tool is admitted later.
- Task 1.3.2 `delegable: yes`, `parallelizable: yes`
  - Define annotation QA flow and reviewer separation rules.
  - Handoff artifact: a QA-state transition checklist for draft, reviewed, and approved samples.
  - Keep centralized with the lead engineer: the approval threshold for test data and the operator-curation policy.

### Slice 1.4: Split Materialization And Leakage Checks
- `subagent-friendly: yes`
- Prerequisite: schema, label, and annotation plans are locked
- Owned scope: benchmark suites, partitioning, leakage detection, and minimum-corpus checks
- Required inputs: dataset tiers, split policy, hard-negative policy, evaluation suites
- Required outputs: split materialization plan, leakage-check plan, quota checks, and suite composition requirements
- Merge point back to the lead integrator: one canonical split-policy and suite-materialization plan
- Validation responsibility: lead integrator verifies the suite plan matches the seeded milestone gate wording exactly

Tasks:
- Task 1.4.1 `delegable: yes`, `parallelizable: yes`
  - Define benchmark-suite materialization and quota checks.
  - Handoff artifact: a suite-by-suite checklist for `oracle_seen_print`, `oracle_unseen_print`, `oracle_unseen_art`, `oracle_unseen_set`, `hard_negative`, and `scene_video_multicard`.
  - Keep centralized with the lead engineer: the exact minimum counts and gating thresholds.
- Task 1.4.2 `delegable: yes`, `parallelizable: yes`
  - Define split leakage checks and partition invariants.
  - Handoff artifact: a leakage-detection checklist covering raw-image exclusivity, synthetic-child inheritance, and held-out set disjointness.
  - Keep centralized with the lead engineer: the final acceptance wording for Gate 1.

## Expected Artifacts And Deliverables
- Execution-ready data-pipeline planning doc for later implementation
- Schema and manifest plan for the ML workspace
- Tier A bootstrap manifest and reference-image ingestion plan
- Layout inventory and derived-label plan
- Annotation workflow and QA plan
- Split materialization and leakage-check plan

## Acceptance Criteria
- The milestone doc encodes Gate 1 exactly as written in `evaluation.md`
- The doc preserves the current runtime and browser invariants
- The doc explicitly says which slices and tasks can be delegated to subagents
- The doc is detailed enough that a later implementer can begin the data-layer work without reopening milestone scope

## Test And Evaluation Requirements
- Cross-check the milestone wording against:
  - `docs/planning/recognition-ml/data-and-labels.md`
  - `docs/planning/recognition-ml/evaluation.md`
  - `docs/planning/recognition-ml/runtime-integration.md`
- Confirm the doc does not imply any learned-model training or runner integration yet
- Confirm the plan keeps the training corpus separate from retention artifacts
- Confirm the bootstrap path is explicit and does not weaken Gate 1

## Rollback Or Fallback Plan
- If any data-layer assumption proves too broad, narrow it in the execution plan before implementation starts.
- If any split or label rule conflicts with the seeded docs, keep the seeded docs authoritative and revise the execution plan only.
- If annotation workflow complexity grows, keep Milestone 1 focused on curation and schema discipline rather than detector design.

## Risks And Stop-And-Replan Triggers
- Risk: the data plan drifts into model design or implementation detail too early.
- Risk: layout support gets silently broadened instead of being explicitly routed or failed closed.
- Risk: split policy and suite definitions become inconsistent across docs.
- Risk: bootstrap-only metrics are mistaken for real-capture readiness.
- Stop and replan if:
  - Gate 1 wording cannot be encoded exactly
  - the plan conflates retention artifacts with training data
  - the annotation workflow cannot preserve QA separation for test data

## Parallelization Plan
- Draft schema tooling, layout inventory, and annotation workflow in parallel where possible.
- Keep split materialization and leakage checks centralized so one canonical policy governs all suites.
- Use subagents for the independent drafting work, then reconcile the final wording centrally before Milestone 2 begins.

## Subagent Delegation Guidance
- Use subagents heavily for this milestone because the work is decomposable into schema, labeling, annotation, and split-policy slices.
- Keep the lead integrator responsible for:
  - the canonical Gate 1 wording
  - the exact split policy
  - the final definition of supported and unsupported layout families
  - the distinction between curation data and training data
- When feasible, write the execution doc so later implementers can assign slices to subagents without re-interpreting ownership boundaries.
