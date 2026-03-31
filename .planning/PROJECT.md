# Grimoire

## What This Is

Grimoire is a personal trading-card collection manager that currently starts
with Magic: The Gathering. It helps players and collectors keep an accurate
record of what they own, identify the right print, and understand what their
collection is worth right now, while leaving room for a later paid analytics
layer around value trends and portfolio-style insight.

## Core Value

Users can trust Grimoire as the system of record for what they own and what it
is worth right now.

## Requirements

### Validated

- ✓ Authenticated users can maintain a private, account-backed collection —
  existing brownfield baseline
- ✓ Users can browse an MTG catalog and inspect print-specific detail —
  existing brownfield baseline
- ✓ Users can track finish, condition, and current value on owned copies —
  existing brownfield baseline
- ✓ The app already supports responsive browser access, versioned APIs, and
  Docker-first local operation — existing brownfield baseline

### Active

- [ ] Collection maintenance on desktop and mobile feels reliable enough for
      repeat use
- [ ] Users can confidently distinguish the exact print they own before adding
      it
- [ ] Current-value visibility creates habit without requiring premium
      analytics first
- [ ] The product captures enough retention and usage evidence to justify a
      future paid analytics layer

### Out of Scope

- Native mobile app — responsive mobile web should prove the workflow first
- Camera recognition and condition ML in the near term — they are useful, but
  they should not displace the manual collection loop until that loop is
  trusted
- Deck simulation / full game engine on the main delivery path — it is a
  separate R&D program, not the shortest path to market fit
- Replacing Scryfall immediately — current pre-market-fit learning speed is
  more important than paying the migration cost now

## Context

Grimoire is a brownfield Phoenix 1.8 application that already combines browser
LiveViews, a versioned REST API, a first-party OIDC provider, an MTG catalog,
and a collection subsystem. The product direction is freemium: free collection
tracking and current-value visibility first, then paid analytics about value
change over time if market fit appears real. The strongest immediate product
position is an MTG-first collection tracker that users trust enough to keep up
to date.

## Constraints

- **Tech stack**: Phoenix LiveView, Postgres, and Docker-first local workflows
  stay in place — the current repo is already optimized around that shape
- **Data source**: Scryfall remains the active MTG source for now — speed of
  iteration matters more than source migration before market fit
- **Product sequencing**: Collection truth must come before premium analytics —
  monetizing before the collection loop is sticky would be premature
- **Platform scope**: Responsive mobile web comes before native mobile — it is
  the fastest way to validate mobile collection maintenance
- **Focus**: MTG remains the first serious game target — depth and trust are
  more valuable than broad multi-game reach at this stage

## Key Decisions

| Decision | Rationale | Outcome |
|----------|-----------|---------|
| Keep Scryfall as the active MTG source during pre-market-fit work | It maximizes execution speed while the product is still proving itself | ✓ Good |
| Treat collection truth and current value as the first product milestone | Paid analytics are only meaningful if the underlying collection is trusted | ✓ Good |
| Prioritize responsive mobile web before native capture flows | It validates mobile maintenance without committing to app-store or CV work too early | — Pending |
| Treat paid features as analytics layered on top of free tracking | The free tier must become the canonical collection habit before monetization is introduced | — Pending |

---
*Last updated: 2026-03-31 after GSD new-project initialization*
