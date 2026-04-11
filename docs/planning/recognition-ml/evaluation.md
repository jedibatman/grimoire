# MTG Recognition ML Evaluation

This document defines the benchmark suites, metrics, local runtime gates, and
milestone pass criteria for the learned Oracle-card recognizer.

## Benchmark Suites

Use the same suites defined in `data-and-labels.md`.

### `oracle_seen_print`

- Goal: confirm base closed-world recognition quality.
- Required size: at least `10,000` approved real captures before launch-gating.

### `oracle_unseen_print`

- Goal: confirm Oracle-level generalization across print variants.
- Required size: at least `5,000` captures spanning at least `1,000` Oracle
  cards.

### `oracle_unseen_art`

- Goal: confirm that Oracle recognition is robust to artwork changes across
  reprints of the same Oracle card.
- Required size: at least `3,000` captures spanning at least `500` Oracle cards
  with multiple art variants.

### `oracle_unseen_set`

- Goal: confirm robustness to held-out sets and shifted frame distributions.
- Required size: at least `5` fully held-out sets with at least `2,500`
  captures total.

### `hard_negative`

- Goal: confirm honest rejection and stable failure taxonomy.
- Required composition:
  - at least `1,000` degraded real card captures
  - at least `1,000` visually similar wrong-card captures
  - at least `500` non-card negatives

### `scene_video_multicard`

- Goal: validate the target detector, tracker, and temporal-fusion path.
- Required size:
  - at least `2,000` frames
  - at least `200` short sequences
  - at least `1,500` labeled visible card instances

## Bootstrap Evaluation Staging

Before a meaningful Tier B corpus exists, the project may run bootstrap
evaluations using Tier A reference imagery, Tier C synthetic children, and a
small curated Tier B seed set.

Bootstrap-stage evaluations are allowed to validate:

- manifest and split tooling
- Oracle-index generation
- synthetic-scene generation
- early detector, rectifier, OCR, and retrieval experiments

Bootstrap-stage evaluations must not:

- replace the required real-capture suite sizes below
- be reported as launch-gate evidence
- weaken the requirement that Tier C stays out of final test metrics

## Evaluation Stages

### Scene detection, tracking, and rectification

Measure before OCR or retrieval.

Metrics:

- detection mAP at IoU `0.5`
- card-instance recall
- duplicate-detection rate
- track association score such as IDF1 on `scene_video_multicard`
- corner error normalized by card diagonal
- rectification success rate
- framing-failure precision and recall

Launch gate:

- detection mAP@0.5 >= `0.92`
- card-instance recall >= `98%` on in-scope visible cards
- duplicate-detection rate <= `1%`
- track association score >= `0.90` on `scene_video_multicard`
- normalized corner error p95 <= `0.03`
- rectification success rate >= `99%` on usable-card captures

### Card-part localization

Evaluate on normalized already-card inputs before OCR or retrieval.

Metrics:

- title-region overlap or boundary error
- mana-cost-region overlap or boundary error
- type-line-region overlap or boundary error
- bottom-metadata-band overlap or boundary error
- localization success rate on the active release cohort

Required reporting:

- by layout family
- by release-date bucket or `frame_family`

Phase-2 gate:

- card-part localization clears the active recent-format cohort before older
  release cohorts are admitted
- OCR metrics are not treated as M2 pass criteria until the localized regions
  are stable on that cohort

### OCR

Evaluate only after card-part localization is stable on the active release
cohort. OCR consumes the localized parts, not rough frame-percentage crops.

Metrics:

- character error rate for title, type line, and collector strip
- character error rate for mana cost and text-box fingerprints
- word error rate for title and type line
- title exact-match rate

Launch gate:

- title CER <= `0.08`
- title exact-match rate >= `92%` on approved rectified captures
- mana-cost exact-match rate >= `97%` when mana cost is present

### Oracle retrieval and ranking

Metrics:

- top-1 Oracle accuracy
- top-5 Oracle accuracy
- top-10 Oracle recall
- mean reciprocal rank

Launch gates:

- `oracle_seen_print`
  - top-1 >= `97%`
  - top-5 >= `99%`
  - MRR >= `0.985`
- `oracle_unseen_art`
  - top-1 >= `94%`
  - top-5 >= `98%`
  - top-1 drop from `oracle_seen_print` <= `3` points
- `oracle_unseen_print`
  - top-1 >= `92%`
  - top-5 >= `97%`
- `oracle_unseen_set`
  - top-1 >= `88%`
  - top-5 >= `95%`

Per-family reporting is required for:

- `single_face_physical`
- `multi_panel_front_physical`
- `double_faced_physical`
- `physical_but_out_of_scope`
- `unsupported_layout`

Phase-1 launch support is required only for:

- `single_face_physical`
- `multi_panel_front_physical`
- `double_faced_physical`

The remaining families must fail closed or route to manual fallback until they
receive explicit product scope and data support.

### Art-invariance checks

These checks are required in addition to normal top-k metrics.

Metrics:

- accuracy delta when the art box is masked at inference
- accuracy delta when the art box is heavily blurred at inference
- same-Oracle different-art nearest-neighbor rate in embedding space

Launch gates:

- art-masked top-1 drop <= `2` points on `oracle_seen_print`
- art-blurred top-1 drop <= `2` points on `oracle_seen_print`
- same-Oracle different-art nearest-neighbor rate >= `95%` on
  `oracle_unseen_art`

### Open-set and rejection

Metrics:

- AUROC over match vs reject
- false-match rate at fixed coverage
- ambiguous-match rate on visually similar wrong-card captures
- taxonomy accuracy:
  - percentage of rejections assigned to the correct stable reason bucket

Report at these operating points:

- acceptance coverage at `80%`, `90%`, and `95%`
- false-match rate at each coverage point

Launch gates:

- AUROC >= `0.97`
- false-match rate <= `0.5%` at `90%` coverage
- taxonomy accuracy >= `90%` on the hard-negative suite

### Temporal fusion

Metrics:

- track-level top-1 Oracle accuracy
- track-level top-5 Oracle accuracy
- improvement over best single-frame prediction on the same tracks
- early-commit precision when committing before the final frame

Launch gates:

- track-level top-1 >= single-frame top-1 + `2` points on
  `scene_video_multicard`
- early-commit precision >= `99%` at the tuned commit threshold

### End-to-end runtime

Measure on the current local development machine:

- Apple M4 Pro
- 48 GB RAM
- native macOS runner
- one-photo batch size

Evaluation protocol:

- input image downscaled to max long edge `1600` before detection
- warm the model for `20` runs
- report over the next `200` runs

Record:

- p50 and p95 latency for:
  - detection + rectification
  - OCR
  - embedding + rerank
  - total end-to-end `recognize`
- peak resident memory

Launch gates:

- end-to-end p50 <= `350 ms`
- end-to-end p95 <= `700 ms`
- peak RSS <= `2.5 GB`

## Hard-Negative Suites

Every milestone report must break down performance on these subsets:

- glare-heavy
- dark or underexposed
- motion blur
- tight crop
- partial crop
- sleeved card
- same-color and same-type lookalike
- title-neighbor lookalike
- non-card open set
- art-masked ablations
- art-blurred ablations
- per-layout-family slices

Each subset must report:

- sample count
- top-1 accuracy when the true class is in-scope
- false-match rate
- primary failure reason distribution

## Calibration Procedure

Calibration is a required stage, not a last-minute tuning pass.

Procedure:

1. Train the detector, OCR helpers, and ranking model on train.
2. Fit the match threshold and ambiguity margin on validation only.
3. Freeze thresholds before any final test run.
4. Evaluate all benchmark suites without changing thresholds.
5. Run art-masked and art-blurred ablation reports before promotion.

Threshold semantics:

- `match_threshold`
  - minimum reranker score required for `match`
- `ambiguity_margin`
  - minimum gap between best and runner-up score required to avoid
    `ambiguous_match`

## Milestone Gates

### Gate 1: Data pipeline ready

- schemas implemented
- annotation QA flow defined
- at least `1,000` approved Tier B captures
- all benchmark suites materialized, including `oracle_unseen_art` and
  `scene_video_multicard`

### Gate 2: Baseline learned recognizer ready

- detector, tracker, and rectifier meet scene-detection gates
- active-cohort card-part localization gate passes
- OCR title exact-match rate >= `88%` after localized-part gating
- `oracle_seen_print` top-5 >= `97%`
- art-masked top-1 drop <= `3` points in early ablation

### Gate 3: Calibrated rejection ready

- false-match rate <= `1.0%` at `90%` coverage
- taxonomy accuracy >= `85%`
- hard-negative suite present with required composition
- temporal-fusion evaluation is present for `scene_video_multicard`

### Gate 4: Print-ranker follow-up ready

- Oracle baseline passes all launch gates
- print-follow-up metrics are reported separately and do not regress Oracle
  launch behavior

### Gate 5: Segmentation research justified

- entered only if post-launch error analysis shows segmentation triggers from
  `architecture.md`

## Reporting Format

Every evaluation run must produce:

- model version
- dataset manifest hash
- split manifest hash
- calibration version
- metric table by suite
- latency table
- top false-positive clusters
- top false-negative clusters
- taxonomy confusion table
- per-layout and per-layout-family metric tables

Store the report as Markdown plus machine-readable JSON in the future ML
workspace.
