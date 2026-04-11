# MTG Recognition ML Data And Labels

This document defines the dataset tiers, label derivation rules, manifest
schemas, annotation policy, negative sampling plan, and split policy for the
learned Oracle-card recognizer.

## Source Of Truth

Use these local sources as the canonical metadata base:

- `catalog_oracle_cards`
- `catalog_prints`
- Scryfall-derived local bulk data already imported by Grimoire
- curated capture manifests stored under the future ML dataset workspace

Do not make the temporary recognition-retention store the canonical training
corpus. Training captures must enter the corpus through explicit operator
curation or an explicit future consent flow.

## Dataset Tiers

### Tier A: Canonical reference imagery

Purpose:

- bootstrap the Oracle index
- generate synthetic crops
- support retrieval prototypes
- provide same-Oracle different-art pairs when multiple printings exist

Sources:

- imported local print imagery URIs from `catalog_prints`
- current test/reference assets under `native/recognizer/assets/reference/`

Rules:

- Tier A can be used for training and retrieval prototyping.
- Tier A cannot be the only evaluation source for launch gates.
- Tier A samples from multiple printings of the same Oracle card should be
  grouped and tagged so art-invariance tests can be constructed explicitly.
- Tier A plus Tier C is the allowed bootstrap path when a large Tier B corpus
  does not exist yet.
- Any Tier A or Tier C bootstrap results must be reported separately from
  launch-gate metrics and must not be presented as evidence that the real-data
  gates are satisfied.
- Bootstrap execution may scope Tier A first by the newest supported release
  cohort and then work backward by `released_at` as additional frame styles are
  admitted.

### Tier B: Curated real single-card captures

Purpose:

- primary training and validation source for real-world behavior
- detector and rectification supervision
- OCR and quality-gate tuning

Rules:

- one image contains one dominant front-face card
- lighting, sleeves, surfaces, and camera distances should vary
- capture provenance must be tracked
- annotation QA is required before the sample is eligible for validation or
  test

### Tier C: Synthetic augmentations

Purpose:

- broaden lighting, blur, perspective, crop, and background variation
- upweight rare Oracle cards and rare layout buckets

Rules:

- every synthetic sample must point back to a Tier A or Tier B parent sample
- synthetic samples may train the detector, OCR-region model targets, and
  embedding head
- synthetic samples must not appear in final test metrics

### Tier D: Hard-failure captures

Purpose:

- measure open-set honesty and recovery behavior
- pressure-test degraded and ambiguous paths

Required categories:

- glare-heavy card photos
- dark or motion-blurred card photos
- tight crops and partial-card crops
- visually similar but distinct cards
- non-card negatives:
  - condition-assist cards
  - card backs
  - tokens and emblems
  - playmats or sleeves with no card

### Tier E: Scene and video captures

Purpose:

- support the target multi-card detection and tracking architecture
- let the detector learn `MTG-card-like object in context` instead of only
  isolated cropped cards

Rules:

- may contain multiple visible cards
- must preserve per-frame or per-track provenance
- should reuse the same per-card recognition labels after each card is cropped
  and rectified
- should include clutter, overlap, partial visibility, and varied tabletop or
  play-surface contexts

## Artifact Schemas

All manifests are JSON Lines unless a later implementation document chooses
Parquet for scale. The logical schema must remain the same.

### `captures.jsonl`

One row per raw image.

```json
{
  "capture_id": "uuid",
  "image_path": "relative/path/to/image.jpg",
  "source_tier": "A|B|C|D",
  "source_kind": "reference|real_capture|synthetic|hard_negative",
  "oracle_card_id": "uuid|null",
  "print_id": "uuid|null",
  "set_code": "string|null",
  "released_at": "YYYY-MM-DD|null",
  "frame_family": "magic_15|post_8th_edition|pre_8th_edition|future|unknown|null",
  "collector_number": "string|null",
  "art_variant_key": "string|null",
  "capture_device": "string|null",
  "capture_context": "desk|playmat|sleeved|unsleeved|unknown",
  "consent_scope": "operator_curated|synthetic|unknown",
  "created_at": "ISO-8601 timestamp"
}
```

### `annotations.jsonl`

One row per capture annotation package.

```json
{
  "capture_id": "uuid",
  "card_bbox_xyxy": [x1, y1, x2, y2],
  "card_corners_xy": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]],
  "orientation": "upright|rotated_90|rotated_180|rotated_270",
  "occluded": false,
  "glare_bucket": "none|light|moderate|heavy",
  "blur_bucket": "sharp|soft|blurred",
  "crop_bucket": "full|tight|partial",
  "ocr_regions": {
    "title": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]],
    "mana_cost": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]],
    "type_line": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]],
    "text_box": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]],
    "art_box": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]],
    "collector_strip": [[x1, y1], [x2, y2], [x3, y3], [x4, y4]]
  },
  "segmentation_mask_path": "relative/path/to/mask.png|null",
  "annotator": "string",
  "qa_status": "draft|reviewed|approved"
}
```

For Tier E scene/video data, extend with additive scene fields instead
of redefining per-card labels:

```json
{
  "scene_id": "uuid",
  "frame_index": 0,
  "track_id": "string",
  "detection_group_id": "uuid"
}
```

### `derived_labels.jsonl`

One row per capture with labels derived from local MTG metadata.

```json
{
  "capture_id": "uuid",
  "oracle_card_id": "uuid|null",
  "print_id": "uuid|null",
  "color_identity": ["W", "R"],
  "top_level_types": ["instant"],
  "layout": "normal",
  "layout_family": "single_face_physical",
  "released_at": "YYYY-MM-DD|null",
  "frame_family": "magic_15|post_8th_edition|pre_8th_edition|future|unknown|null",
  "face_count": 1,
  "title_text": "Lightning Bolt",
  "mana_cost_text": "{R}",
  "type_line_text": "Instant",
  "text_box_fingerprint": ["deal 3 damage", "any target"],
  "collector_number_text": "150",
  "set_code_text": "m11",
  "negative_class": "none|non_card|wrong_card|unknown_card"
}
```

### `splits.jsonl`

One row per capture-to-split assignment.

```json
{
  "capture_id": "uuid",
  "benchmark_suite": "oracle_seen_print|oracle_unseen_art|oracle_unseen_print|oracle_unseen_set|hard_negative|scene_video_multicard",
  "partition": "train|val|test",
  "stratification_key": "layout:type:color_bucket"
}
```

### `oracle_index.jsonl`

One row per Oracle prototype entry used by the retriever.

```json
{
  "oracle_card_id": "uuid",
  "prototype_id": "uuid",
  "embedding_path": "relative/path/to/vector.npy",
  "source_capture_ids": ["uuid", "uuid"],
  "layout": "normal",
  "color_identity": ["W", "R"],
  "top_level_types": ["instant"]
}
```

## Label Derivation Rules

### Oracle target

- `oracle_card_id` is the primary recognition label.
- For positive captures, it is copied from the local print record's
  `oracle_card_id`.
- For hard negatives and unknown-card captures, it is `null`.

### Print metadata

- `print_id`, `set_code`, and `collector_number` are auxiliary labels.
- They support the future print-ranker phase and OCR evaluation.
- They must not change the initial primary target away from Oracle-card
  recognition.
- `art_variant_key` is an evaluation-only grouping field used to measure
  robustness across reprints with different artwork.

### Color identity

- Source: local Oracle payload `color_identity`.
- Representation: ordered array of unique symbols drawn from `W`, `U`, `B`,
  `R`, `G`.
- Colorless is encoded as an empty array and handled as an implicit sixth case
  by downstream logic.

### Top-level types

- Source: local Oracle payload `type_line`.
- Rule:
  - take the substring before the first ` " - " ` or ` " -- " ` separator used
    in normalized type lines
  - lowercase the tokens
  - intersect with:
    - `artifact`
    - `battle`
    - `creature`
    - `enchantment`
    - `instant`
    - `land`
    - `planeswalker`
    - `sorcery`
- Store as a sorted unique array.

### Layout

- Source: local print payload `layout`.
- Store the raw normalized Scryfall layout string for the print.
- The supported physical allow-list is derived from local non-digital catalog
  records only.
- Layouts with fewer than `200` total samples are collapsed into `other_layout`
  for training, while the raw layout stays preserved in the manifest.

### Layout family

- Source: versioned recognition-bundle mapping over the raw imported `layout`
  value.
- Supported initial-deployment families:
  - `single_face_physical`
  - `multi_panel_front_physical`
  - `double_faced_physical`
- Explicit non-initial-deployment buckets:
  - `physical_but_out_of_scope`
  - `unsupported_layout`
- Purpose:
  - route preprocessing and OCR expectations
  - stratify evaluation
  - keep future support for new raw layout values explicit

### Release-era metadata

- `released_at`: print release date copied from the local catalog when known.
- `frame_family`: model-facing mask-routing family derived from the raw Scryfall `frame` field.
- Initial bootstrap policy:
  - start with the newest supported frame cohort
  - prove clean card-part localization there first
  - then expand backward by release date instead of mixing all eras at once

### OCR targets

- `title_text`: canonical visible front-face card title.
- `mana_cost_text`: canonical front-face mana-cost string when present.
- `type_line_text`: canonical visible front-face type line.
- `text_box_fingerprint`: normalized key phrases from visible printed rules
  text, used as fuzzy auxiliary evidence rather than exact Oracle wording.
- `collector_number_text`: print-level collector number when visible.
- `set_code_text`: lowercase print set code when visible.

Treat these as training or evaluation targets only after card-part localization
is stable. `ocr_regions` are geometric supervision first and OCR targets
second. Prefer title, mana cost, type line, and text-box fingerprints over
artwork for Oracle-card matching once the localized parts are clean.

## Annotation Policy

Required annotations for every Tier B and Tier D sample:

- one dominant card bounding box
- four card corners
- title, mana-cost, type-line, text-box, art-box, and collector-strip polygons
- glare bucket
- blur bucket
- crop bucket
- occlusion flag
- QA status
- raw layout value and derived layout family

Required annotations for Tier E scene/video samples:

- one row per visible card instance
- scene or frame identifier
- track identifier when the same card persists across frames
- per-instance box or corners
- link from each instance to the same Oracle and auxiliary labels used by the
  single-card recognizer after rectification

Optional annotations:

- full segmentation mask
- expansion-symbol polygon
- foil-reflection polygon

Annotation QA rules:

- validation and test samples require `qa_status = approved`
- training samples require at least `reviewed`
- a different reviewer must approve test samples

## Negative Sampling

### Easy negatives

- random Oracle cards with no title overlap and no attribute overlap

### Hard negatives

Sample at least `50%` of retrieval negatives from these pools:

- same layout and same top-level type
- same supported physical layout family with different Oracle cards
- same or adjacent color-identity bucket
- title-string near neighbors from normalized title text
- visually similar card families discovered by false-positive mining
- alternate prints of other Oracle cards with similar frame treatment
- same Oracle card with different artwork, used as positives in Oracle training
  but as explicit art-invariance checks in evaluation

### Open-set negatives

Include these as explicit `negative_class != none` examples:

- condition-assist cards
- card backs
- tokens
- emblems
- playmats
- sleeves without visible cards
- non-MTG trading cards if available

## Split Policy

Use five core benchmark suites plus one scene/video suite.

### 1. `oracle_seen_print`

- Oracle card and print both appear in training.
- Purpose: measure base recognition quality on known content.

### 2. `oracle_unseen_print`

- Oracle card appears in training.
- Held-out print does not appear in training.
- Purpose: measure Oracle-level generalization across print variants.

### 3. `oracle_unseen_art`

- Oracle card appears in training.
- Held-out captures use different artwork from the training captures for that
  same Oracle card.
- Purpose: measure art invariance directly for an Oracle-first recognizer.

### 4. `oracle_unseen_set`

- Entire held-out set codes are absent from training.
- Oracle cards in this suite may or may not have appeared through other prints.
- Purpose: measure set-shift and print-distribution shift.

### 5. `hard_negative`

- Non-match and degraded-capture suite.
- Purpose: pressure-test rejection behavior and recovery honesty.

### 6. `scene_video_multicard`

- Multi-card frame and short-track suite.
- Purpose: measure detector, tracker, and temporal-fusion quality on the target
  architecture.

Partition rules:

- Oracle-level base split: `70% train / 15% val / 15% test`
- Stratify by:
  - layout bucket
  - layout-family bucket
  - top-level type bucket
  - color-identity bucket
- When `art_variant_key` is present, keep at least one held-out art variant per
  eligible Oracle card for the `oracle_unseen_art` suite.
- The same raw image may appear in only one partition.
- Synthetic children must stay in the same partition as their parent source and
  may not appear in test.
- Held-out sets for `oracle_unseen_set` must be disjoint from training and
  validation for that suite.

## Local Dataset Workspace

The eventual implementation should keep ML artifacts outside the Phoenix source
tree and version only manifests, schema docs, and tiny fixtures in git.

Planned workspace layout:

```text
tmp/recognition-ml/
  raw/
  annotations/
  manifests/
  embeddings/
  checkpoints/
  exports/
```

The production docs in this directory remain the source of truth for schema and
split semantics even if the physical storage backend changes later.
