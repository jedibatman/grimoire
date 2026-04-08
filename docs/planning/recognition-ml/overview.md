# MTG Recognition ML Overview

This directory defines the planning package for the target Magic: The
Gathering recognition architecture. The current Grimoire single-card
recognition seam is an integration adapter onto that architecture, not the
thing that should dictate the model design.

The target outcome is a detailed implementation spec. The current user
contract remains:

`single staged card photo -> local recognizer -> match/no_match -> explicit
print confirmation or manual fallback`

Current implemented references:

- Elixir boundary: `src/lib/grimoire/recognition.ex`
- Request and result structs:
  - `src/lib/grimoire/recognition/request.ex`
  - `src/lib/grimoire/recognition/result.ex`
- Runtime adapter: `src/lib/grimoire/recognition/runtime.ex`
- Browser capture flow: `src/lib/grimoire_web/live/catalog_live/index.ex`
- Current native matcher: `native/recognizer/`
- Smoke proof of explicit print confirmation: `e2e/recognition.spec.js`

## Goals

- Replace the current reference corpus matcher with a learned local-first
  pipeline while preserving Grimoire's current `match` / `no_match` boundary.
- Optimize the research and training loop for a local Apple Silicon Mac,
  specifically the current M4 Pro development machine with 48 GB RAM.
- Choose the architecture based on the best long-term MTG recognition design,
  not on minimizing deltas from the current matcher or current single-card
  entrypoint.
- Preserve the product's trust boundary: recognition may navigate the user to
  the matched Oracle card, but it must not auto-create or auto-edit collection
  rows.
- Recognize the exact Oracle card first and keep exact print disambiguation as
  a follow-up ranking and confirmation step.
- Make Oracle recognition robust to artwork changes across reprints. Stable
  textual and frame-structure signals must outrank artwork similarity for the
  Oracle decision.
- Support honest rejection for low-confidence, ambiguous, or badly framed
  captures instead of forcing a false match.
- Keep the recognizer local-catalog-first. The runtime must not depend on live
  per-request upstream MTG API lookups.

## Non-goals

- Exact print recognition as the first shipped target.
- Automatic collection writes or skipping the existing print confirmation step.
- Replacing the current browser capture coaching with a separate mobile camera
  app.
- Making dense semantic segmentation a phase-1 dependency.
- Requiring cloud GPUs to get the first learned pipeline working.
- Letting the current Grimoire single-card request shape lock the internal
  model architecture.
- Shipping every planned scene, video, and print-disambiguation surface in the
  first implementation milestone.

## Current Deployment Profile

- Input: one front-face photo of one mostly isolated physical card.
- Output target: exact Oracle-card match or an honest `no_match`.
- Follow-up: exact print selection stays in the existing UI.
- Runtime target: native macOS inference behind the current command-based
  runtime seam.
- Export target: Core ML `mlprogram` package for future Apple Neural Engine
  optimization.
- Oracle matching is text-and-structure-first:
  - title line, mana cost, type line, text-box structure, and layout are
    primary
  - artwork is auxiliary and must not dominate ranking
- Layout support is limited to physical, product-relevant MTG card layouts in
  phase 1. Digital-only or otherwise out-of-scope layout values must fail
  closed until they are explicitly reviewed and added.

## Target Architecture

The target architecture is broader than the current deployment profile:

- multi-card scene detection
- live camera or video-feed support
- per-card tracking across frames
- temporal evidence fusion before committing to a recognition result

That system should be understood as two linked stages:

1. `MTG-card-instance detection`
   - find each visible MTG-card-like object in the frame
   - localize its box or corners
   - maintain track identity across nearby frames
2. `Per-card recognition`
   - rectify each detected card
   - run OCR, attribute prediction, Oracle ranking, and rejection

Important distinction:

- Detection should learn `this looks like an MTG card instance in a scene`
  using card frame geometry, overall layout priors, and coarse card-face
  structure.
- Detection should not depend on fully reading the title, mana cost, or rules
  text to decide that a card is present.
- Recognition is where the model decides which Oracle card it is.

## Architecture Guardrails

The internal model stack must be chosen for the target architecture first.
The current Grimoire single-card path is an adapter over that stack.

- Keep scene detection and per-card recognition as separate modules even if the
  current product path only passes one card at a time.
- Keep internal interfaces centered on `detected card crop -> rectified crop ->
  recognition result` so a future detector can fan out over many cards.
- Treat the current single-card request contract as an external boundary only,
  not as proof that the internal pipeline should only ever reason about one
  card.
- Keep detector labels, rectification labels, and recognition labels stored
  separately so a future multi-card scene dataset can reuse the same
  recognition stack.

## Preserved Product Boundaries

- Public result fields remain stable:
  - `status`
  - `oracle_card_id`
  - `name`
  - `confidence`
  - `failure_reason`
  - `message`
- Current failure taxonomy remains stable:
  - `degraded_quality`
  - `ambiguous_match`
  - `framing_failure`
- The authenticated browser flow remains explicit:
  - stage a photo
  - recognize
  - if matched, navigate to Oracle-card detail
  - confirm the exact print before saving
- Recognition retention policy stays separate from ML dataset curation. The
  temporary 24-hour operator retention path is not a training-data ingestion
  pipeline.
- `GET /api/health/recognition` remains the operator health probe and keeps the
  same degraded-state semantics.

## Primary User Flow

1. User stages one card photo on `/catalog/mtg/cards`.
2. Browser capture coaching provides optional local hints before recognition.
3. The runtime receives the staged upload through the existing
   `Recognition.Runtime.SystemAdapter` contract.
4. The runtime detects and rectifies the card, runs quality checks, OCR, coarse
   attribute heads, and Oracle-card ranking.
5. If the runtime is confident, it returns a `match` with an `oracle_card_id`
   and confidence score.
6. Grimoire navigates to the Oracle-card detail page and preserves explicit
   print confirmation.
7. If the runtime is not confident, it returns `no_match` with a stable failure
   reason and recovery copy; the user can retry, search, or continue with
   manual add.

## Glossary

- Oracle card: the canonical MTG card concept keyed by Scryfall `oracle_id`,
  represented locally by `catalog_oracle_cards`.
- Print: a specific printing keyed by Scryfall print UUID and represented
  locally by `catalog_prints`.
- Candidate ranker: the model and scoring logic that orders possible Oracle
  cards for a rectified capture.
- Quality gate: the logic that decides whether the input is usable enough to
  attempt ranking or should fail early as degraded or framed incorrectly.
- Rejection gate: the calibrated thresholding logic that converts a ranked
  candidate list into either `match` or `no_match`.
- Rectification: perspective correction that warps the detected physical card
  into a normalized portrait crop before OCR and ranking.
- Art invariance: the property that Oracle-card recognition stays stable across
  reprints whose artwork changes while the underlying Oracle card remains the
  same.
- Hard negative: a non-target capture deliberately chosen to induce false-match
  pressure, such as lookalike cards, bad glare, or non-card objects.

## Doc Map

- `architecture.md`: model stages, prototype order, scoring, and rejection.
- `data-and-labels.md`: dataset tiers, label rules, schemas, and split policy.
- `evaluation.md`: benchmark suites, metrics, and local latency gates.
- `runtime-integration.md`: preserved runtime contract, packaging, and rollout.
- `roadmap.md`: phased milestones, risks, and exit criteria.
- ADRs:
  - `adr-001-oracle-first-recognition.md`
  - `adr-002-detection-rectification-before-segmentation.md`
  - `adr-003-pytorch-mps-and-coreml-primary-stack.md`

## External References

- [PyTorch MPS backend](https://docs.pytorch.org/docs/stable/notes/mps)
- [Core ML Tools overview](https://apple.github.io/coremltools/docs-guides/source/overview-coremltools.html)
- [Core ML conversion formats](https://apple.github.io/coremltools/docs-guides/source/target-conversion-formats.html)
- [Core ML multifunction models](https://apple.github.io/coremltools/docs-guides/source/multifunction-models.html)
- [MLX](https://github.com/ml-explore/mlx)
- [Vision feature prints](https://developer.apple.com/documentation/vision/analyzing-image-similarity-with-feature-print)
- [VNRecognizeTextRequest](https://developer.apple.com/documentation/vision/vnrecognizetextrequest)
- [Faster R-CNN](https://docs.pytorch.org/vision/stable/models/generated/torchvision.models.detection.fasterrcnn_resnet50_fpn.html)
- [Mask R-CNN](https://docs.pytorch.org/vision/stable/models/generated/torchvision.models.detection.maskrcnn_resnet50_fpn.html)
