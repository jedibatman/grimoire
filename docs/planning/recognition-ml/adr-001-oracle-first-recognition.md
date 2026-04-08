# ADR-001: Oracle-First Recognition Baseline

- Status: Accepted
- Date: 2026-04-06

## Context

Grimoire's current recognition flow already stops at Oracle-card confirmation
and then requires explicit print selection before saving a collection row. The
local catalog currently contains far more prints than Oracle cards, and exact
print recognition depends on smaller visual details such as set symbols,
collector-number regions, finish treatment, and frame variants.

The planning decision is whether the first learned recognizer should target:

- exact Oracle card
- exact print
- or only coarse attribute extraction

## Decision

The first learned recognizer targets the exact Oracle card.

Exact print recognition is a follow-up phase that uses OCR and print-specific
metadata after the Oracle match is already known.

## Consequences

- The primary label is `oracle_card_id`.
- The runtime continues returning one `oracle_card_id` for `match`.
- The browser flow stays aligned with the existing explicit print-confirmation
  step.
- Stable Oracle evidence such as title, mana cost, type line, text-box
  fingerprints, and frame structure must outrank artwork similarity in the
  Oracle decision.
- Print metadata such as set code and collector number are still collected as
  auxiliary labels for the later print-ranker phase.
- Evaluation focuses first on Oracle-card top-k accuracy and open-set honesty,
  not exact-print launch metrics.
- Evaluation must include an explicit unseen-art suite so the Oracle baseline
  is proven against reprints whose artwork differs.

## Alternatives Considered

### Exact print first

Rejected because it increases class count, annotation pressure, OCR dependence,
and false-precision risk before the Oracle baseline is trusted.

### Attribute extraction only

Rejected because it does not satisfy the existing product goal of navigating
the user to the matched Oracle card.

## Locked Decision

Grimoire v1 learned recognition is Oracle-first. Exact print recognition is not
the initial runtime contract.
