# Phase 1 Discussion: Collection Tracking MVP

## Phase Intent

Phase 1 is the first real product phase after the initial foundation work.

The purpose is not to build the whole vision. The purpose is to prove that a
user will actually maintain a meaningful trading-card collection in Grimoire
because the product is easy enough to keep current and useful enough to revisit.

For this phase, the core questions are:

- what do I own?
- which print is it?
- what is it worth right now?

If Phase 1 does not answer those clearly and reliably, later analytics,
camera-assisted capture, deck tooling, and engine research are premature.

## Product Position for Phase 1

The Phase 1 product should feel like:

- a trusted personal collection system of record
- strongly MTG-first
- mobile-friendly in the browser
- print-aware, finish-aware, and condition-aware
- useful even without any premium analytics layer

The right framing is not "Magic super-app."

The right framing is:

**A collection tracker that players and collectors trust enough to keep up to
date.**

## What Must Be True at the End of Phase 1

By the end of Phase 1:

- a user can build a meaningful MTG collection in the app
- the user can find and distinguish the right print
- the user can maintain finish and condition data without friction
- the user can see current value at both card and collection level
- the responsive mobile web experience is good enough that collection updates
  do not require a desktop
- the product captures enough usage signals to tell whether retention and
  monetization exploration are justified

## In Scope

### 1. Collection truth

This is the center of the phase.

The app should support:

- add/edit/remove owned cards
- one row per physical copy in storage
- grouped-summary presentation for usability
- print-aware MTG selection
- finish and condition tracking
- notes where useful

### 2. MTG catalog and print disambiguation

The catalog is not the product by itself, but it is essential infrastructure
for collection truth.

Phase 1 needs:

- strong MTG card search and browse
- concept-first browsing with print-specific confirmation
- reliable print identity
- clean print detail
- enough metadata to reduce user uncertainty when adding cards

### 3. Current valuation visibility

Phase 1 should show current value, but only as a snapshot.

That means:

- print-level market pricing where available
- card-level value visibility in the collection
- collection total value
- clear handling of unknown finish or missing price data

This is useful enough to create habit without dragging the app into historical
analytics too early.

### 4. Responsive mobile web

Mobile support is part of Phase 1, but only as a responsive web experience.

That means:

- add-card flow works well on a phone
- search and print confirmation are usable on smaller screens
- collection browse and edit flows are touch-friendly
- no native app commitment yet

### 5. Product instrumentation

Phase 1 should produce evidence, not just features.

The app should be able to answer:

- did users create real collections?
- how many cards did they add?
- do they come back after new acquisitions?
- do they revisit the value-related surfaces?
- how much of usage is mobile?

Without this, Phase 2 becomes guesswork.

## Explicitly Out of Scope

These should stay out of Phase 1:

- historical value tracking
- premium subscription mechanics
- camera recognition
- automated condition grading
- binder / batch scan import
- deck builder
- deck analytics
- game-engine or gameplay simulation work

Each of those can look attractive, but each one weakens focus if pulled into
the first real product phase.

## Recommended Product Decisions

### MTG only for now

The app may become multi-game later, but the product should behave like a
serious MTG product in Phase 1 rather than a generic TCG shell.

The important tradeoff:

- broader game support increases addressable market later
- narrow MTG focus increases depth, trust, and execution quality now

### Free tier only in Phase 1

The collection loop should not compete with monetization complexity yet.

Do not add billing, plan enforcement, or premium packaging in this phase.
Instead, gather evidence for what users value enough to pay for later.

### Manual-first intake

Manual add/search/print confirmation should be excellent before camera-assisted
capture exists.

If manual intake is weak, computer vision will only hide the real UX problem
instead of solving it.

### Current value only

Current value is in scope because it reinforces usefulness and trust.
History is not.

The user should be able to see:

- what a card is worth now
- what the collection is worth now

But not yet:

- gain/loss
- trends
- portfolio movement

### Trust over automation

When there is a tradeoff between speed and correctness, Phase 1 should favor
correctness.

Users will forgive a slightly slower add flow before they forgive a wrong card,
wrong print, or misleading value.

## Proposed Implementation Slices

### Slice A: Collection truth loop

Focus:

- collection create/edit/delete
- grouped summaries
- finish/condition support
- collection totals

This is the minimum loop that makes the product real.

### Slice B: MTG add-card UX

Focus:

- search
- concept vs print disambiguation
- print detail confirmation
- collection add flow from catalog

This is where trust is won or lost.

### Slice C: Current valuation surfaces

Focus:

- print market prices
- card-level value display
- collection total value
- missing-price/unknown-finish states

This makes the product feel materially better than a static spreadsheet.

### Slice D: Mobile browser polish

Focus:

- touch-friendly add/edit flows
- responsive collection browse
- detail pages that work well on small screens

This should happen before any native or CV conversation.

### Slice E: Instrumentation and retention hooks

Focus:

- key usage events
- collection-size milestones
- repeat-visit tracking
- value-view engagement

This is what tells you whether Phase 2 is justified.

## Risks

### Risk 1: Collection setup is too much work

If initial population is too painful, users will never reach the point where
valuation or analytics matter.

Mitigation:

- optimize manual add flow first
- reduce print ambiguity
- keep add/edit interactions fast on mobile

### Risk 2: Users do not trust print identity

If users suspect the app is mixing prints, flavor names, or valuations
incorrectly, retention will suffer quickly.

Mitigation:

- keep print detail explicit
- prefer explainable UI over overly compressed UI
- keep finish and condition state visible

### Risk 3: Value visibility is interesting but not habit-forming

Users may like seeing current totals but still not maintain the collection.

Mitigation:

- measure maintenance behavior, not just initial curiosity
- evaluate whether value surfaces lead to repeat usage

### Risk 4: Product scope drifts toward adjacent features

Decks, camera capture, and simulation are all attractive, but they can easily
fragment Phase 1.

Mitigation:

- treat anything not required for collection truth as a later phase
- judge new ideas against the Phase 1 success question: does this help users
  keep an accurate collection?

## Success Metrics

Phase 1 should exit only if it can show evidence in areas like:

- collection creation rate
- median cards added per active user
- repeat collection updates
- return visits after acquisition events
- card-detail and value-surface engagement
- mobile completion rate for add/edit flows

The goal is not vanity traffic.
The goal is maintenance behavior.

## Exit Criteria

Phase 1 is done when:

- the collection loop feels reliable and polished
- mobile web is good enough for real use
- users are maintaining meaningful collections
- current-value visibility is used and understood
- the product team has enough retention and engagement data to decide whether
  to build premium analytics next

## Recommended Discussion Questions

Before planning execution, these are the most important questions to answer:

1. What is the smallest useful definition of a "meaningful collection" for
   market-fit validation?
2. Which metrics should define Phase 1 success: repeat visits, cards added,
   collection value views, or some combination?
3. How polished does mobile need to be before you can say "native is not
   needed yet"?
4. Which parts of current valuation must be visible in free to build habit
   without undermining a later paid analytics tier?
5. What explicit product promises should be avoided so that camera/CV and deck
   features remain optional future expansions instead of implied commitments?

## Recommendation

Phase 1 should be treated as:

- collection truth
- current value visibility
- mobile-friendly maintenance
- retention measurement

That is enough to learn whether there is a real product here.

Anything beyond that should need a very strong justification to enter the
phase.
