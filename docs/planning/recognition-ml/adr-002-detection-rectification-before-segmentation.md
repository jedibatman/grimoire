# ADR-002: Detection And Rectification Before Segmentation

- Status: Accepted
- Date: 2026-04-06

## Context

The user proposed semantic segmentation as a potentially valuable foundation for
Magic-card recognition. The capture target, however, is one mostly isolated
physical card with a rigid rectangular frame. The current browser flow already
contains deterministic framing and quality coaching, and the production contract
needs only an honest Oracle-card `match` or `no_match`.

The planning decision is whether phase 1 should start with:

- detection plus corner-based rectification
- or segmentation-first training and dense masks

## Decision

Phase 1 starts with one-class card detection, corner refinement, and
perspective rectification.

Semantic segmentation is an optional later research branch that activates only
if post-baseline error analysis shows that clutter, sleeves, overlapping
objects, or contour failures materially dominate remaining errors.

## Consequences

- Phase 1 annotation cost stays lower because boxes, corners, and OCR regions
  are required, while dense masks remain optional.
- The runtime uses classical geometry after detection to recover card corners.
- `framing_failure` stays tied to detection, corner, and aspect-ratio problems.
- The serving stack stays simpler and easier to export to Core ML.

## Alternatives Considered

### Segmentation first

Rejected because it adds dense-label cost before there is evidence that masks
are the main bottleneck.

### Pure heuristic contour finding with no detector

Rejected because real captures will include backgrounds and lighting variation
that benefit from a learned detector.

## Revisit Trigger

Reconsider segmentation only if one of these happens after the Oracle baseline
is calibrated:

- background clutter or sleeves drive more than `20%` of remaining false
  negatives
- overlapping objects drive more than `10%` of remaining false positives
- corner-refinement failures remain the dominant framing issue

## Locked Decision

Grimoire's learned recognizer starts with detection and rectification, not
segmentation-first training.
