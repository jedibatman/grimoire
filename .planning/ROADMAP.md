# Roadmap: Grimoire

## Overview

Grimoire should move from a trusted MTG collection tracker into a
portfolio-style analytics product without skipping the foundation that makes
those analytics meaningful. The roadmap therefore climbs in order: collection
truth first, paid insight second, workflow acceleration third, then adjacent
product lines like decks, condition-assist, and simulation only after the core
collection habit is established.

## Phases

**Phase Numbering:**
- Integer phases (1, 2, 3): Planned milestone work
- Decimal phases (2.1, 2.2): Urgent insertions (marked with INSERTED)

- [ ] **Phase 1: Collection Tracking MVP** - Make Grimoire the trusted system
      of record for what a user owns and what it is worth right now
- [ ] **Phase 2: Paid Analytics Layer** - Validate willingness to pay for
      portfolio-style collection insight
- [ ] **Phase 3: Mobile Capture Acceleration** - Reduce collection-entry
      friction with camera-assisted workflows
- [ ] **Phase 4: Deck Builder and Deck Analytics** - Connect owned inventory to
      active play behavior
- [ ] **Phase 5: Condition-Assist Research** - Explore confidence-aware
      condition suggestions without replacing human judgment
- [ ] **Phase 6: Simulation / Engine R&D** - Investigate automated deck testing
      as a separate research program

## Phase Details

### Phase 1: Collection Tracking MVP
**Goal**: Solve “what do I own?” and “what is it worth now?” with enough trust
and usability that users maintain a meaningful MTG collection in Grimoire.
**Depends on**: Nothing (first phase)
**Requirements**: [COL-01, COL-02, COL-03, COL-04, CAT-01, CAT-02, CAT-03,
VAL-01, VAL-02, VAL-03, MOB-01, MOB-02, OBS-01]
**Success Criteria** (what must be TRUE):
  1. User can add, edit, remove, and review owned MTG cards with reliable
     print, finish, and condition identity.
  2. User can see current card-level and collection-level value without leaving
     the collection workflow.
  3. User can maintain the collection from a phone browser without major
     friction.
  4. Product instrumentation can show whether users create real collections and
     come back to keep them current.
**Plans**: 3 plans

Plans:
- [x] 01-01-PLAN.md — Tighten the core collection truth loop with grouped stats, name-first ordering, and a summary-plus-list collection home
- [ ] 01-02-PLAN.md — Polish concept-first search, print confirmation, and restart-on-reselect add flows
- [ ] 01-03-PLAN.md — Improve mobile collection maintenance with explicit add contexts and internal product signals

### Phase 2: Paid Analytics Layer
**Goal**: Test whether value-history and portfolio-style insight are strong
enough to support a paid tier.
**Depends on**: Phase 1
**Requirements**: [ANA-01, ANA-02, ANA-03]
**Success Criteria** (what must be TRUE):
  1. User can inspect historical collection value over time instead of only a
     current snapshot.
  2. User can identify notable value movers, losers, and concentration trends.
  3. Premium analytics can be packaged separately from free collection
     tracking.
**Plans**: TBD

Plans:
- [ ] 02-01: Build collection valuation history and snapshot infrastructure
- [ ] 02-02: Deliver premium analytics surfaces and packaging boundaries

### Phase 3: Mobile Capture Acceleration
**Goal**: Reduce mobile card-entry friction while preserving user trust through
confirmation.
**Depends on**: Phase 2
**Requirements**: [CAP-01, CAP-02]
**Success Criteria** (what must be TRUE):
  1. User can start card entry from a camera-assisted flow with manual
     confirmation.
  2. Camera-assisted entry is materially faster than manual search for common
     add scenarios.
  3. Trust stays high because users can still verify and correct the selected
     print before saving.
**Plans**: TBD

Plans:
- [ ] 03-01: Build mobile capture UX and image intake pipeline
- [ ] 03-02: Add identification assistance with confirmation-first ergonomics

### Phase 4: Deck Builder and Deck Analytics
**Goal**: Connect owned inventory to deck-building and play-adjacent decision
support.
**Depends on**: Phase 3
**Requirements**: [DECK-01, DECK-02]
**Success Criteria** (what must be TRUE):
  1. User can create and maintain deck lists in Grimoire.
  2. User can compare deck requirements against owned inventory and acquisition
     gaps.
  3. Deck workflows increase repeat engagement beyond pure collection updates.
**Plans**: TBD

Plans:
- [ ] 04-01: Add deck CRUD and list management
- [ ] 04-02: Add ownership-aware deck analytics and gap views

### Phase 5: Condition-Assist Research
**Goal**: Explore whether condition suggestions can accelerate entry without
undermining trust.
**Depends on**: Phase 4
**Requirements**: [COND-01, COND-02]
**Success Criteria** (what must be TRUE):
  1. User can receive a coarse condition suggestion with clear confidence.
  2. User can override any suggestion immediately and keep manual control.
  3. The research path does not force automated grading into the core product
     before it is trustworthy.
**Plans**: TBD

Plans:
- [ ] 05-01: Build the labeled-data and evaluation pipeline
- [ ] 05-02: Prototype confidence-aware condition suggestions

### Phase 6: Simulation / Engine R&D
**Goal**: Investigate automated deck testing as a separate research track
without derailing the core collection product.
**Depends on**: Phase 5
**Requirements**: [ENG-01, ENG-02]
**Success Criteria** (what must be TRUE):
  1. Simulation work remains explicitly separate from the main collection
     roadmap.
  2. Technical feasibility, staffing, and scope are understood before any major
     engine commitment.
  3. Any simulation output is positioned as research rather than a requirement
     for market-fit success.
**Plans**: TBD

Plans:
- [ ] 06-01: Define the simulation research scope and architecture options
- [ ] 06-02: Prototype a narrow testing loop for deck experimentation

## Progress

| Phase | Plans Complete | Status | Completed |
|-------|----------------|--------|-----------|
| 1. Collection Tracking MVP | 1/3 | In Progress | 01-01 |
| 2. Paid Analytics Layer | 0/2 | Not started | - |
| 3. Mobile Capture Acceleration | 0/2 | Not started | - |
| 4. Deck Builder and Deck Analytics | 0/2 | Not started | - |
| 5. Condition-Assist Research | 0/2 | Not started | - |
| 6. Simulation / Engine R&D | 0/2 | Not started | - |
