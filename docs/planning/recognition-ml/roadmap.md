# MTG Recognition ML Roadmap

This roadmap is the execution order for the learned recognition program. It is
ordered around the target MTG recognition architecture first, then the current
Grimoire single-card integration surface. Each phase is gated. Later phases do
not start until the prior phase exits cleanly.

## Phase 0: Planning-doc package and contracts

Deliverables:

- the docs in this directory
- locked ADRs for target, architecture, and stack
- stable runtime-contract spec

Exit criteria:

- a new engineer can implement the work without unresolved product questions
- current UI and runtime invariants are clearly listed

Primary risks:

- planning drift back toward the current Grimoire runtime seam as the design
  center
- ambiguity about Oracle-first vs print-first

Mitigation:

- keep the current seam and browser flow documented as an adapter boundary, not
  as the architecture constraint

## Phase 1: Data pipeline and dataset curation

Deliverables:

- dataset workspace layout
- manifest generators
- Tier A bootstrap manifest and reference-image ingestion path
- annotation tooling choice
- first approved Tier B and Tier D corpora
- first approved Tier E scene/video corpus bootstrap
- split manifests for all benchmark suites
- first raw-layout inventory and physical-layout family mapping from the local
  catalog

Exit criteria:

- all schemas from `data-and-labels.md` implemented
- at least `1,000` approved Tier B captures
- at least `500` hard negatives
- first `scene_video_multicard` split is materialized
- split leakage checks pass
- supported physical layout values are inventoried and mapped into the initial
  deployment families

Primary risks:

- real capture corpus grows too slowly
- training corpus is confused with temporary retention artifacts

Mitigation:

- require explicit operator curation or explicit future consent
- allow Tier A plus Tier C bootstrapping while Tier B grows
- keep bootstrap metrics explicitly separate from launch-gate evidence
- current execution may begin from catalog-linked reference imagery as an
  explicit bootstrap concession until more real captures can be collected from
  the operator's own collection

## Phase 2: Geometry-first card-part localization on normalized card images

Deliverables:

- release-date-scoped bootstrap corpora that work from the newest supported
  frame cohort backward
- geometry-first localization of stable card parts on already-card inputs,
  starting with recent `single_face_physical` / `normal`
- part-localization evaluation artifacts and region-quality metrics for title,
  mana-cost, type-line, and bottom metadata bands
- layout-family-aware localization contracts that later OCR and lookup stages
  can consume without reopening geometry assumptions
- whole-image corpus matching retained only as a control baseline, not the
  production direction

Exit criteria:

- the recognizer can localize stable card parts on rectified or catalog-linked
  card images without assuming the model knows every card image verbatim
- current execution proves part localization on the active recent-format Tier A
  bootstrap cohort before expanding backward by release date
- supported physical layout families are explicit, starting with
  `single_face_physical` and failing closed elsewhere
- OCR and metadata lookup are explicitly downstream of clean part localization,
  not peers of rough template crops
- this phase is ready to feed later scene and photo handling rather than being
  blocked on it

Primary risks:

- the implementation drifts back into rough fixed crops or whole-image corpus
  matching instead of learning stable card geometry
- release-era differences are mixed too early, hiding whether failures are due
  to formatting drift or weak localization
- layout-specific region definitions become brittle across card families

Mitigation:

- keep geometry and stable frame landmarks primary until the localized parts
  are clean enough for OCR
- keep the whole-image matcher as comparison-only control, never as the product
  target
- expand support by physical layout family and release cohort, newest first,
  rather than by memorizing every card image

## Phase 3: Scene detector, tracker, rectifier, and layout routing

Deliverables:

- scene detector
- short-track association module
- corner refinement and rectification
- layout-family router
- integration that feeds scene or photo inputs into the Phase 2 part localizer
  before any OCR or metadata lookup stage
- reproducible detection training scripts on the M4 Pro

Exit criteria:

- Gate 2 from `evaluation.md` passes
- detector outputs can represent more than one card without architectural
  rewrite
- supported physical layout families have explicit pass/fail behavior
- scene and photo handling feed the geometry-first part localizer instead of
  bypassing it

Primary risks:

- detector quality is good enough on isolated cards but weak in clutter
- rectification is unstable on angled or overlapping cards
- the scene stack absorbs identity logic that belongs in the anatomy-first
  recognizer

Mitigation:

- keep the scene stack responsible for locating and rectifying candidate card
  faces only
- preserve oriented geometry in the detector output contract
- keep the Phase 2 recognizer as the only identity layer and keep its
  OCR-and-structure-first guardrails intact

## Phase 4: Temporal fusion, calibration, and rejection hardening

Deliverables:

- temporal fusion module
- calibrated match threshold
- calibrated ambiguity margin
- hard-negative mining loop
- taxonomy reports for all rejection cases

Exit criteria:

- Gate 3 from `evaluation.md` passes
- temporal-fusion gates pass on `scene_video_multicard`
- false-match rate is low enough for trusted user guidance
- failure reasons remain mappable to the current UI copy

Primary risks:

- closed-set accuracy looks strong while open-set behavior remains unsafe
- ambiguity handling collapses into degraded-quality overuse

Mitigation:

- make open-set metrics first-class launch gates
- report taxonomy confusion explicitly

## Phase 5: Native macOS serving path and current Grimoire adapter

Deliverables:

- Core ML export script
- versioned recognition bundle
- Swift macOS runner
- native local smoke and benchmark harness

Exit criteria:

- end-to-end latency and memory gates pass on the M4 Pro
- `GRIMOIRE_RECOGNITION_COMMAND` can target the new runner without Elixir-side
  changes

Primary risks:

- research model does not convert cleanly to Core ML
- native runner becomes accurate but too slow

Mitigation:

- maintain a latency-oriented Prototype B model
- keep Core ML export in the loop before final model selection

## Phase 6: Print-ranker follow-up

Deliverables:

- print-level reranker design
- OCR-assisted set and collector disambiguation
- UI plan for presenting print candidates when Oracle recognition succeeds

Exit criteria:

- Oracle launch metrics remain intact
- print-level metrics are reported separately and do not widen the initial trust
  boundary

Primary risks:

- print-first pressure leaks back into the Oracle baseline
- tiny print features require much denser OCR or annotation than expected

Mitigation:

- keep Oracle-first locked by ADR
- stage print ranking only after Oracle calibration is complete

## Phase 7: Optional segmentation research

Deliverables:

- R&D subset with dense masks
- segmentation prototype report
- recommendation memo to adopt or reject segmentation in the production path

Exit criteria:

- one of the trigger thresholds from `architecture.md` is met
- segmentation prototype materially improves the measured failure clusters

Primary risks:

- annotation cost exceeds benefit
- segmentation complicates serving without materially improving trust

Mitigation:

- keep this phase opt-in and evidence-driven

## Cross-phase Risks

- Local-only training may hide future deployment constraints.
- Native macOS serving may diverge from Docker and Linux paths.
- MTG metadata drift may create stale labels if dataset manifests are not pinned.

## Cross-phase Mitigations

- pin dataset and split hashes in every report
- keep the runtime JSON envelope stable across implementations
- preserve the current matcher as fallback until the learned runner proves
  parity in supported environments
