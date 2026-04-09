# MTG Recognition ML Architecture

This document specifies the target learned MTG recognition architecture. The
current Grimoire single-card runtime contract is treated as a compatibility
adapter over this stack, not as the design center.

## Stage Graph

```mermaid
flowchart LR
  A["Raw frame or photo"] --> B["Scene detector"]
  B --> T["Track manager or single-frame grouping"]
  T --> C["Corner refinement and rectification"]
  C --> D["Quality gate"]
  D -->|usable| E["Vision OCR on rectified crop"]
  C --> R["Region slicer"]
  D -->|bad frame| X["framing_failure"]
  E --> I["OCR text features"]
  R --> F["Shared non-art region encoder"]
  F --> G["Attribute heads"]
  F --> H["Oracle embedding head"]
  I --> J["Candidate prefilter"]
  G --> J
  H --> J
  J --> K["Oracle reranker"]
  K --> U["Temporal fusion or single-frame score"]
  U --> L["Rejection gate"]
  L -->|confident| M["match oracle_card_id"]
  L -->|low score| N["degraded_quality"]
  L -->|small margin| O["ambiguous_match"]
```

## Target Model Stack

### 1. Scene detector and track proposal front end

- Train an MTG-card-instance detector in PyTorch on MPS.
- The design target is a multi-instance detector that can scale to tabletop
  scenes and live video instead of a detector specialized only for one staged
  upload.
- Preferred detector family:
  - one-stage, low-latency detector with oriented-box or corner outputs
  - benchmark YOLO-style and DETR-style candidates for the production path
  - keep a `torchvision` Faster R-CNN control only as a debug and comparison
    baseline, not as the architecture lock
- Detector target:
  - detect `this looks like a visible MTG card face in the scene`
  - use geometric and layout priors from the card frame, not OCR-level card
    identity, to decide that a card instance exists
  - emit one or more MTG-card detections per frame
  - expose corners or oriented geometry whenever possible so rectification does
    not depend on a second heavy model
- Tracking target:
  - maintain track identity across nearby frames
  - accumulate per-track evidence before final Oracle commitment when video is
    available
  - collapse to single-frame grouping when the input is just one still image

### 2. Corner refinement and rectification

- Use the detector's oriented geometry or corner outputs as the first
  rectification proposal.
- Refine within each detected card crop using lightweight geometry instead of a
  separate segmentation model by default.
- Within each detected card crop:
  - run edge and contour extraction
  - fit the dominant quadrilateral
  - validate clockwise corner order
  - compute a homography into a normalized portrait crop
- Normalize every accepted crop to `744 x 1039` RGB before OCR and ranking.
- Reject as `framing_failure` when:
  - a valid quadrilateral is not found
  - edge support covers less than 60% of the perimeter
  - normalized aspect ratio falls outside `0.69..0.76`

### 3. Quality gate

- The first implementation can keep this stage deterministic, but the
  architecture should allow a learned quality head later if empirical results
  justify it.
- Compute on the rectified crop:
  - blur score using Laplacian variance
  - highlight clipping ratio
  - dark-pixel ratio
  - OCR title confidence
  - detector confidence
- Emit `degraded_quality` when any of these conditions are true:
  - blur score below the tuned minimum
  - highlight clipping ratio above the tuned maximum
  - dark-pixel ratio above the tuned maximum
  - OCR title confidence below the tuned minimum and embedding score also fails
    the match threshold
- Preserve `framing_failure` only for box, corner, or aspect problems.

### 4. OCR and structured text extraction

- Use `VNRecognizeTextRequest` on the rectified crop in the native macOS
  runner.
- Extract and normalize these regions:
  - title line
  - mana cost line
  - type line
  - rules-text box
  - collector strip
- Before OCR is attempted, localize these card parts geometrically from the
  normalized card frame. OCR must consume those localized parts rather than
  rough percentage-based crops.
- The initial part-localization target is the newest supported
  `single_face_physical` frame cohort, then older cohorts are added by
  `released_at` working backward.
- Persist OCR outputs as structured auxiliary features:
  - normalized text
  - confidence
  - region source
- OCR is not an M2 entry criterion. It becomes primary Oracle evidence only
  after the localized parts are stable on the active release cohort.
- Treat OCR features with this priority:
  - title and mana cost are primary
  - type line and text-box fingerprints are secondary
  - collector strip is print-follow-up only
- Do not require exact full rules-text equality because older physical prints
  may differ from later Oracle wording. Use fuzzy text fingerprints and partial
  matches rather than exact rules-text equality.

### 4.5. Layout-family router

The runtime must route rectified crops through layout-aware preprocessing before
final Oracle ranking.

Use local imported print metadata as the source field and collapse supported
raw layout values into these model-facing families:

- `single_face_physical`
  - examples: `normal`, `leveler`, `class`, `saga`, `case`
- `multi_panel_front_physical`
  - examples: `split`, `flip`, `adventure`, `prototype`, `mutate`
- `double_faced_physical`
  - examples: `transform`, `modal_dfc`, `meld`
- `physical_but_out_of_scope`
  - physical layout values present in the catalog but not yet included in the
    target recognition scope
- `unsupported_layout`
  - digital-only, unknown, or not-yet-reviewed imported layout values

Routing rules:

- `single_face_physical`
  - use the default geometry-first part localizer and OCR targets after part
    localization is stable
- `multi_panel_front_physical`
  - use panel-aware part localization before OCR and ranking
  - compare title, mana-cost, and type-line features against the primary visible
    panel first
- `double_faced_physical`
  - treat the visible face as one panel at inference time
  - require face-aware candidate metadata during ranking
- `physical_but_out_of_scope`
  - fail closed to manual fallback until the product explicitly includes those
    objects
- `unsupported_layout`
  - fail closed to `degraded_quality` or manual fallback until support is added

Implementation rules:

- the raw layout allow-list comes from the non-digital local catalog
- only physical, product-relevant layouts are promoted into the supported
  families
- digital-only or otherwise irrelevant layouts are not silently folded into the
  supported families
- the family mapping is versioned in the recognition bundle
- new raw layout values must be surfaced in evaluation reports instead of being
  silently absorbed

### 5. Region-aware non-art encoder

- Train a shared encoder on Oracle-stable regions instead of using artwork as
  the primary signal.
- Required input regions:
  - title band
  - mana-cost band
  - type-line band
  - text-box crop
  - low-resolution whole-card context crop
- The art box is excluded from the primary encoder inputs.
- A separate low-weight art/context branch is allowed only as an auxiliary
  feature for cases where OCR is weak, but it must never dominate the Oracle
  decision.
- Training must include art-invariance augmentation:
  - random masking of the art box on at least `40%` of positive samples
  - same-Oracle different-art positive pairs in metric learning
  - synthetic art replacement or blur in at least `20%` of Tier C samples
- Consumers:
  - coarse attribute heads
  - Oracle embedding head
- Prototype order:
  - Prototype A: ResNet-50-sized baseline for quality and debugging
  - Prototype B: MobileNet-sized latency candidate for Core ML export
- Promotion rule:
  - keep the smaller model if it loses at most `1.5` top-5 Oracle points on
    the validation set and improves native macOS p95 latency by at least `30%`

### 6. Attribute heads

Predict these heads from the shared encoder:

- `color_identity`
  - multilabel over `W`, `U`, `B`, `R`, `G`
  - implicit colorless when no colors are active
- `top_level_type`
  - multilabel over:
    - `artifact`
    - `battle`
    - `creature`
    - `enchantment`
    - `instant`
    - `land`
    - `planeswalker`
    - `sorcery`
- `layout`
  - multiclass over the local allow-list of imported Scryfall layouts
- `layout_family`
  - multiclass over the supported physical layout families above
- Optional auxiliary heads after baseline parity:
  - face count
  - legendary flag
  - frame-style bucket

These heads are used to narrow candidates and to explain disagreement, not to
replace exact-card ranking.

### 7. Oracle embedding head and retrieval

- Train an embedding head on the region-aware non-art inputs with metric-
  learning loss.
- Index at the Oracle-card level, not the print level.
- Build one Oracle prototype vector per Oracle card from:
  - curated clean real captures
  - multiple printings with different art treatments when available
  - synthetic augmentations
- Organize Oracle prototypes by layout family so structurally incompatible
  layouts are filtered before ranking.
- At runtime:
  - produce one capture embedding from non-art regions
  - prefilter the local catalog with attribute and layout-family agreement
  - search the Oracle prototype index among surviving candidates
  - return the top `k = 20` Oracle candidates to the reranker

### 8. Oracle reranker

- Rerank the top-20 Oracle candidates using a weighted score with these inputs:
  - non-art embedding similarity
  - title OCR similarity
  - mana-cost OCR similarity
  - type-line OCR similarity
  - text-box fingerprint similarity
  - attribute-head agreement
  - layout-family agreement
  - detector confidence
  - quality-gate penalties
  - optional low-weight art/context similarity
- Default reranker weights:
  - non-art embedding similarity: `0.30`
  - title OCR similarity: `0.25`
  - mana-cost and type-line OCR similarity: `0.20`
  - text-box fingerprint similarity: `0.10`
  - attribute agreement: `0.08`
  - layout-family agreement: `0.07`
  - detector confidence: `0.05`
- Optional art/context similarity may contribute at most `0.05` of the final
  score and defaults to `0.00` in the first milestone.
- Apply a negative penalty when OCR or attributes strongly contradict the best
  candidate, even if low-level visual similarity is high.

### 9. Temporal fusion

- When the input includes multiple frames for the same tracked card, aggregate
  evidence before the final rejection decision.
- Required track-level signals:
  - best-frame reranker score
  - mean reranker score over the track
  - OCR agreement across frames
  - disagreement count for title, mana cost, or layout family
  - quality-weighted confidence
- Fusion policy:
  - prefer stable agreement across frames over a single sharp but contradictory
    frame
  - downweight frames with glare, blur, or unstable corners
  - allow early commit only when both score and agreement clear calibrated
    thresholds
- The current single-photo adapter uses the same interface with a one-frame
  track.

### 10. Art-invariance guardrails

- The Oracle decision must be stable under art masking. If masking or heavily
  blurring the art box causes a large drop in Oracle accuracy, the model is too
  art-dependent and does not pass baseline promotion.
- Same-Oracle captures from different art treatments should cluster together in
  embedding space more tightly than different-Oracle captures with similar
  artwork palettes.
- Print-specific visual cues such as expansion symbols, collector strips, and
  artwork may inform later print ranking but must not be relied on to decide
  the initial Oracle match.

## Rejection Strategy

Map the final decision to the existing failure taxonomy:

- `framing_failure`
  - no valid in-scope card detection after scene selection
  - invalid corners or unusable homography
  - rectified aspect ratio outside the accepted range
- `degraded_quality`
  - quality gate fails
  - best reranker score is below the calibrated match threshold
- `ambiguous_match`
  - best reranker score clears the match threshold
  - but the margin to the runner-up stays below the calibrated ambiguity margin

Initial calibration rules:

- Learn one global match threshold on the validation set.
- Learn one global ambiguity margin on the validation set.
- Revisit per-layout thresholds only if global calibration produces more than
  `20%` relative performance loss on any major layout bucket.

## Semantic Segmentation Position

Semantic segmentation is not the initial backbone.

Use segmentation only as a later branch when error analysis shows one of these
conditions:

- background clutter or sleeves drive more than `20%` of remaining false
  negatives
- overlapping objects drive more than `10%` of remaining false positives
- corner refinement becomes the dominant failure mode after detector quality is
  acceptable

If that trigger is met, prototype a Mask R-CNN-style branch or a dedicated
region-segmentation model on the R&D subset only. Keep the main production
contract unchanged.

## Native Runtime Shape

- Preferred serving target: thin macOS runner written in Swift that loads:
  - Core ML `mlprogram` model package
  - Vision OCR request
  - local Oracle prototype index
- Internal runner pipeline should stay modular:
  - scene detection
  - per-card rectification
  - per-card recognition
  - final single-result selection for the current external contract
- The runner must preserve the current CLI shape:
  - `recognizer health`
  - `recognizer recognize`
- The runner keeps the same outer JSON result contract and may add only
  additive fields such as:
  - `runtime`
  - `width`
  - `height`
  - `layout_family`
  - `detections`
  - `track_id`
  - `top_candidates`
  - `ocr`
  - `quality`
  - `model_version`

## Current Single-card Adapter

The current Grimoire product surface still consumes one resolved recognition
result per request. That adapter should sit on top of the broader architecture
instead of redefining it.

Adapter shape:

```mermaid
flowchart LR
  A["Uploaded photo"] --> B["Scene detector"]
  B --> C["Single-card selector"]
  C --> D["Per-card rectification"]
  D --> E["Per-card Oracle recognizer"]
  E --> F["Single-frame fusion"]
  F --> G["Stable match/no_match envelope"]
```

Adapter rules:

- keep card detection weights separate from recognition weights
- keep the rectification stage reusable per crop
- avoid coupling OCR or Oracle-ranking code to a single global image state
- keep feature extraction deterministic per rectified card crop so multiple
  tracked cards can reuse the same recognizer
- let the adapter select the dominant in-scope card for the current UI without
  collapsing the underlying multi-card runner into a single-card-only design

## External References

- [PyTorch MPS backend](https://docs.pytorch.org/docs/stable/notes/mps)
- [Core ML Tools overview](https://apple.github.io/coremltools/docs-guides/source/overview-coremltools.html)
- [Core ML conversion formats](https://apple.github.io/coremltools/docs-guides/source/target-conversion-formats.html)
- [Vision feature prints](https://developer.apple.com/documentation/vision/analyzing-image-similarity-with-feature-print)
- [VNRecognizeTextRequest](https://developer.apple.com/documentation/vision/vnrecognizetextrequest)
- [Faster R-CNN](https://docs.pytorch.org/vision/stable/models/generated/torchvision.models.detection.fasterrcnn_resnet50_fpn.html)
- [Mask R-CNN](https://docs.pytorch.org/vision/stable/models/generated/torchvision.models.detection.maskrcnn_resnet50_fpn.html)
