# Recognition ML Annotation Workflow

This document turns the Milestone 1 annotation slice into an operator-facing
workflow. It defines how raw captures move into approved manifest rows without
weakening the launch-gate rules in `data-and-labels.md` and `evaluation.md`.

## Tool Of Record

- Annotation tool: CVAT
- Normalized capture source: `captures.jsonl`
- Normalized annotation export: `annotations.jsonl`

CVAT is the human annotation surface. The normalized JSONL manifests remain the
source of truth for downstream training, split materialization, and evaluation.

## Capture Classes

- Tier A: canonical reference imagery used for retrieval prototyping and
  synthetic generation
- Tier B: curated real single-card captures
- Tier C: synthetic samples derived from Tier A or Tier B parents
- Tier D: hard-failure and negative captures
- Tier E: scene and video captures

Tier C is allowed to bootstrap detector and recognizer training, but it does
not satisfy launch-gate requirements for real-capture evaluation.

## Bootstrap Path

When the project does not yet have a large Tier B corpus, it may start with:

- Tier A reference images from the local catalog
- Tier C synthetic children generated from Tier A or an early Tier B seed set
- a small real Tier B seed set used for honest spot checks and early failure
  discovery

This bootstrap path is valid for standing up the pipeline, retrieval index,
synthetic-scene generation, and early OCR or detector experiments. It is not a
replacement for the real-capture benchmark suites or Gate 1 approval counts.

## Required Provenance

Every capture row must preserve provenance before it can enter the curated
corpus:

- `capture_id`
- `image_path`
- `source_tier`
- `source_kind`
- `created_at`

Tier C rows must also carry:

- `parent_capture_id`
- inherited Oracle and print provenance when the parent has it
- partition inheritance from the parent during split materialization

Synthetic children must never move into `test`, even if their parent is held
out for evaluation.

## CVAT To Manifest Normalization

Each CVAT task export is normalized into one row per capture instance.

Required normalized fields for Tier B and Tier D:

- `capture_id`
- `card_bbox_xyxy`
- `card_corners_xy`
- `orientation`
- `occluded`
- `glare_bucket`
- `blur_bucket`
- `crop_bucket`
- `ocr_regions`
- `raw_layout`
- `layout_family`
- `annotator`
- `qa_status`

Required additive fields for Tier E:

- `scene_id`
- `frame_index`
- `track_id`
- `detection_group_id`

Tier E rows still use the same `capture_id` and per-card geometry fields as the
single-card manifests. The scene fields are additive; they do not redefine the
base instance schema.

## QA Promotion Rules

- `draft` means the instance is not eligible for training or evaluation.
- `reviewed` means the instance is eligible for training only.
- `approved` means the instance is eligible for validation or test assignment.
- Validation and test captures must be `approved`.
- A different reviewer must approve test-bound captures.

The normalized manifest should preserve both `annotator` and `reviewer` when
available so approval separation can be audited later.

## Synthetic Data Policy

Synthetic generation is allowed and encouraged where it improves detector and
rectifier coverage, but it must stay explicit and measurable.

- Tier C must point back to a Tier A or Tier B parent through
  `parent_capture_id`.
- Every synthetic recipe should be reproducible from its parent plus
  transformation metadata stored outside the evaluation manifests.
- Synthetic samples may support detector, OCR-region, and non-art encoder
  training.
- Synthetic samples must be excluded from final launch-gate metrics.
- Synthetic samples should be reported separately in ablation runs so gains are
  visible without contaminating real-capture quality claims.

## Operator Notes

- Prefer bounding boxes and corners that reflect the visible physical card, not
  the full frame of glare or sleeve edge.
- When a capture is ambiguous, preserve the uncertainty through `qa_status`
  instead of forcing a confident label.
- If a raw layout value is missing from the current layout-family map, keep the
  raw value in the manifest and route the family to `unsupported_layout` until
  the versioned map is updated.
