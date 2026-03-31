# Trading Card Collection Product Roadmap

## Vision

Build a personal trading-card collection platform that starts with Magic: The
Gathering, becomes the user’s trusted collection system of record, and later
earns subscription revenue through portfolio-style analytics around collection
value over time.

Longer term, extend the platform into:

- deck building
- deck analytics
- camera-assisted collection intake
- condition-assist tooling
- eventually, a separate R&D track for gameplay simulation

## Strategic Principle

The product should climb this ladder in order:

1. collection truth
2. valuation trust
3. analytics habit
4. mobile capture acceleration
5. deck intelligence
6. gameplay simulation research

Anything that skips the earlier steps increases the risk of building advanced
capabilities on top of an unproven foundation.

## Product Shape

### Free tier

Free should make Grimoire valuable enough to become the canonical collection
database:

- account + synced collection
- print-aware card catalog
- add/edit/remove cards
- finish and condition tracking
- current card and collection value snapshot
- responsive mobile-friendly experience

### Paid tier

Paid should monetize insight rather than basic ownership:

- historical value tracking
- trend lines and portfolio-style charts
- movers / losers / concentration views
- richer breakdowns and premium reports
- alerts and watchlists later
- deck-level analytics later

## Roadmap Phases

## Phase 0: Product Foundation and Market-Fit Instrumentation

Goal:

- make the current collection product measurable and trustworthy

Deliver:

- stable account and collection model
- print-aware MTG catalog
- condition and finish support
- current-value collection summary
- analytics-ready event and snapshot model
- clear product metrics

Exit criteria:

- users create real collections, not just trial records
- repeat usage exists
- valuation views are used

## Phase 1: Collection Tracking MVP

Goal:

- solve "what do I own?" and "what is it worth now?"

Deliver:

- polished collection management UX
- strong search, print disambiguation, and add/edit flows
- responsive mobile browser experience
- grouped collection summaries
- current valuation at card and collection level

Explicitly out of scope:

- camera recognition
- condition ML
- deck simulation

Exit criteria:

- collection maintenance is repeat behavior
- users trust identity, finish, and condition handling

## Phase 2: Paid Analytics Layer

Goal:

- test willingness to pay for portfolio-like insight

Deliver:

- historical valuation snapshots
- portfolio charting
- gain/loss style views
- movers, concentration, and breakdown dashboards
- premium analytics packaging

Why now:

- the user’s stated monetization thesis is analytics
- this is the earliest serious paid-value layer

Exit criteria:

- strong engagement with value views
- explicit demand for history and analytics
- trial or beta users convert on premium insight

## Phase 3: Mobile Capture Acceleration

Goal:

- reduce collection-entry friction on mobile

Deliver:

- camera-ready responsive flows
- camera-assisted card identification with human confirmation
- single-card capture before any batch workflow

Do not promise yet:

- automatic condition grading
- one-tap binder import

Exit criteria:

- camera-assisted add flow is materially faster than manual search
- user trust remains high because confirmation is preserved

## Phase 4: Deck Builder and Deck Analytics

Goal:

- connect owned cards to active play behavior

Deliver:

- deck list CRUD
- import/export
- ownership matching
- missing-card views
- deck value and cost-to-complete
- legality and structural deck analytics

Why it matters:

- gives the collection meaning in play
- creates additional engagement loops
- expands the analytics subscription surface

Exit criteria:

- decks are used regularly
- users derive value from ownership-aware deck analysis

## Phase 5: Condition-Assist Research

Goal:

- assist, not replace, user condition judgment

Deliver:

- research pipeline for labeled image data
- coarse condition-band suggestions
- confidence-driven UX with manual override

Why later:

- hard problem
- trust-sensitive
- lower priority than card identification

Exit criteria:

- acceptable confidence on coarse bands
- user trust is maintained

## Phase 6: Simulation / Engine R&D

Goal:

- investigate automated deck testing without derailing the core product

Deliver:

- small-scope research only at first
- explicit architectural and staffing plan separate from the main product roadmap

Why separate:

- a serious MTG engine is effectively its own product and platform

Recommendation:

- do not place this on the critical path to monetization

## Technical Guardrails

- keep Scryfall acceptable for current pre-market-fit execution
- avoid deepening one-provider assumptions in core domain logic
- prepare provider-neutral seams for metadata, valuation, and imagery as the
  product matures
- keep mobile web as the first mobile strategy before considering native apps
- treat CV capture and game simulation as separate technical programs, not one
  "AI" bucket

## Recommended Next 3 Planning Deliverables

1. Product requirements doc for the free collection MVP
2. Monetization spec for historical analytics and subscription packaging
3. Capture feasibility brief for camera-assisted identification on mobile

## Summary Recommendation

The most realistic winning path is:

- become the trusted home for a user’s collection
- make current value visible
- sell insight over time
- then use capture and deck features to deepen engagement

The game engine aspiration should stay alive, but off the main roadmap until
the collection + analytics business is clearly working.
