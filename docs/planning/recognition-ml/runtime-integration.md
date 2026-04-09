# MTG Recognition ML Runtime Integration

This document specifies how the target learned recognizer stack plugs into the
current Grimoire product surface. The current single-card runtime seam is a
compatibility adapter, not the architecture constraint.

## Current Seam To Support

The current runtime contract is defined by these files:

- `src/lib/grimoire/recognition.ex`
- `src/lib/grimoire/recognition/request.ex`
- `src/lib/grimoire/recognition/result.ex`
- `src/lib/grimoire/recognition/runtime.ex`
- `src/lib/mix/tasks/recognition.eval.ex`
- `src/lib/grimoire_web/controllers/health_controller.ex`

Current CLI shape:

- `recognizer health`
- `recognizer recognize`

Current request payload:

```json
{
  "image_path": "/absolute/or-staged/path.png",
  "mime_type": "image/png",
  "source": "upload"
}
```

Stable public response envelope:

```json
{
  "status": "match|no_match",
  "oracle_card_id": "uuid|null",
  "name": "string|null",
  "confidence": 0.98,
  "failure_reason": "degraded_quality|ambiguous_match|framing_failure|null",
  "message": "string|null"
}
```

These fields are the stable outer contract and must remain unchanged in both
meaning and type.

Internal runners may carry broader scene-detection and track-level state. The
current single-card adapter is responsible for reducing that richer internal
state to the stable public envelope above.

## Additive Runtime Fields

The learned runner may add extra fields only if existing Elixir callers can
ignore them safely.

Allowed additive fields:

- `runtime`
- `width`
- `height`
- `model_version`
- `layout_family`
- `detections`
- `track_id`
- `top_candidates`
- `ocr`
- `quality`
- `detector`
- `timings_ms`

Example additive payload:

```json
{
  "status": "no_match",
  "oracle_card_id": "10000000-0000-0000-0000-000000000001",
  "name": "Lightning Bolt",
  "confidence": 0.81,
  "failure_reason": "ambiguous_match",
  "message": "Runner-up stayed too close to the best Oracle candidate.",
  "runtime": "recognizer-coreml",
  "model_version": "oracle-ranker-2026-04-06",
  "top_candidates": [
    {
      "oracle_card_id": "10000000-0000-0000-0000-000000000001",
      "name": "Lightning Bolt",
      "score": 0.81
    },
    {
      "oracle_card_id": "10000000-0000-0000-0000-000000000002",
      "name": "Lightning Strike",
      "score": 0.78
    }
  ]
}
```

The Elixir `Result` boundary can continue normalizing the stable fields while
retaining the extra data in `raw`.

## Failure Taxonomy Mapping

Map learned-pipeline outcomes to the existing taxonomy:

- `framing_failure`
  - no valid in-scope card detection selected for the current single-card
    surface
  - no valid quadrilateral
  - invalid aspect ratio after rectification
- `degraded_quality`
  - blur, glare, darkness, or OCR quality gate failure
  - best reranker score below calibrated threshold
- `ambiguous_match`
  - best score clears threshold but the runner-up margin is too small

Do not add a new user-visible failure reason before the Elixir boundary and
browser flow are updated together.

## Packaging And Export Flow

### Training artifact flow

1. Train in PyTorch on MPS.
2. Save:
  - detector checkpoint
  - image encoder checkpoint
  - reranker weights
  - calibration thresholds
  - Oracle prototype index
  - layout-family mapping config
3. Export the selected serving model to TorchScript or `ExportedProgram`.
4. Convert the serving model with `coremltools` to Core ML `mlprogram`.
5. Package the Core ML model, thresholds, OCR config, and Oracle index into one
   versioned runtime bundle.

### Serving bundle layout

```text
recognition-bundle/
  model.mlpackage/
  oracle-index/
  calibration.json
  label-vocab.json
  layout-family-map.json
  runtime-config.json
```

### Native macOS runner

- Preferred implementation: Swift CLI executable.
- Responsibilities:
  - load the Core ML model
  - run Vision OCR
  - load the Oracle prototype index
  - accept the existing JSON request on stdin
  - emit the stable response JSON on stdout
- The existing `Recognition.Runtime.SystemAdapter` can continue invoking it with
  `GRIMOIRE_RECOGNITION_COMMAND`.

## Environment Contract

Preserve these existing environment variables:

- `GRIMOIRE_RECOGNITION_COMMAND`
- `GRIMOIRE_RECOGNITION_TIMEOUT_MS`
- `GRIMOIRE_RECOGNITION_CONFIDENCE_THRESHOLD`
- `GRIMOIRE_RECOGNITION_RUNNER_UP_MARGIN`

Add these for the learned runtime:

- `GRIMOIRE_RECOGNITION_MODEL_DIR`
- `GRIMOIRE_RECOGNITION_INDEX_PATH`
- `GRIMOIRE_RECOGNITION_OCR_MODE`
- `GRIMOIRE_RECOGNITION_MAX_LONG_EDGE`

Deprecation plan:

- `GRIMOIRE_RECOGNITION_REFERENCE_MANIFEST_PATH` remains accepted during
  migration so the existing config and matcher still boot.
- Remove it only after the learned runtime fully replaces the reference corpus
  matcher in all supported environments.

## Rollout Strategy

### Stage 0: Control path stays intact

- keep the current Rust matcher as the control implementation
- keep `mix recognition.eval --dataset smoke` as the current CI contract

### Stage 1: Target runner proves the architecture in research harnesses

- validate the broader detector, tracker, rectifier, OCR, reranker, and
  temporal-fusion stack in offline harnesses first
- do not let the current CLI shape force early internal simplifications

### Stage 2: Learned runner in native macOS only

- point `GRIMOIRE_RECOGNITION_COMMAND` at the new macOS runner for native local
  development
- keep Docker and Linux CI on the current matcher until a supported cross-
  platform learned runner exists

### Stage 3: Offline parity evaluation

- compare learned-runner outputs against the current matcher and curated eval
  manifests
- keep `compare` as a durable operator mode after rollout so future model
  revisions can be evaluated against the current production control path
- do not widen browser or API behavior yet

### Stage 4: Feature-flagged local adoption

- enable the learned runner for native local development behind config only
- preserve the same user-facing recovery paths:
  - retry
  - search fallback
  - manual add

### Stage 5: Production cutover for the current single-card surface

- only after evaluation gates are met
- Docker or Linux deployment must either:
  - gain a supported learned runner, or
  - keep the current matcher as the server/runtime fallback until that work is
    done

### Stage 6: Multi-card and video surfaces

- reuse the existing internal scene-detection and per-card recognition stack
- keep the existing single-card CLI contract as a compatibility entrypoint
- add broader product surfaces without replacing the internal runner

## Browser And API Invariants

The learned runtime must not change these behaviors:

- no auto-creation of collection rows
- no skipping explicit print confirmation
- no new public routes required for recognition
- no new auth boundary
- no new retention behavior
- `GET /api/health/recognition` remains the additive operator probe

Future-compatible invariant:

- the current single-card browser/API flow must stay a thin client of the
  internal recognition stack, so a later multi-card surface can reuse the same
  detector, rectifier, and Oracle recognizer rather than replacing them
- layout-family routing must remain internal to the recognition stack, so new
  physical layouts can be added later without changing the external request
  contract

## Testing Expectations

Keep these contract tests during migration:

- unit tests for request and result normalization
- contract tests for the native runner JSON envelope
- `mix recognition.eval --dataset smoke` or its learned-runner successor
- browser proof that recognition still ends at explicit print confirmation

The implementation may add a new learned-eval dataset command, but it must not
delete the existing stable smoke path until the new path is proven in CI.

## External References

- [Core ML Tools overview](https://apple.github.io/coremltools/docs-guides/source/overview-coremltools.html)
- [Core ML conversion formats](https://apple.github.io/coremltools/docs-guides/source/target-conversion-formats.html)
- [Core ML multifunction models](https://apple.github.io/coremltools/docs-guides/source/multifunction-models.html)
- [VNRecognizeTextRequest](https://developer.apple.com/documentation/vision/vnrecognizetextrequest)
