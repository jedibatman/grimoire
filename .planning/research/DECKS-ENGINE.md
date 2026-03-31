# Decks and Engine Research

## Executive Recommendation

Deck building belongs on the product path.

A full Magic game engine does not.

The engine vision is strategically interesting, but it should be treated as a
long-horizon R&D track that comes only after the product has:

- reliable collection truth
- active user retention
- meaningful deck usage
- a strong enough business to fund a separate simulation effort

## Near-Term Value From Deck Features

Deck features can create real user value much sooner than an engine:

- deck list storage
- import/export
- deck legality checks
- ownership matching against the collection
- missing-card views
- deck value and cost-to-complete
- mana curve and color distribution summaries
- sideboard / maybeboard support

These are practical, understandable, and aligned with the core collection
product.

## Why a Game Engine Is a Separate Program

A serious MTG game engine requires:

- full rules modeling
- card scripting / card-specific behavior
- stack / priority / targeting / replacement effects
- turn structure and multiplayer rules
- ever-expanding card interactions
- meta/opponent modeling

That is not a feature. It is effectively a separate product and platform.

## Recommended Sequencing

### Stage 1: collection-aware deck lists

Build:

- deck CRUD
- import from common list formats
- ownership visibility
- value of owned vs missing cards
- simple deck stats

Why:

- directly useful to players
- complements collection tracking
- creates another repeat-use surface

### Stage 2: deck analytics

Build:

- deck value over time
- ownership completion percentage
- format legality
- card overlap across decks
- expensive cards tied to deck usage

Why:

- strengthens the analytics subscription story
- ties cards to actual play intent

### Stage 3: lightweight deck intelligence

Possible features:

- suggestions based on owned pool
- sideboard or swap insights
- upgrade candidates based on collection gaps

This is still much cheaper and more immediately valuable than simulation.

### Stage 4: simulation research

Only start if:

- deck features are heavily used
- users clearly want testing support
- the company can afford a long R&D track

Possible first research targets:

- limited-scope goldfishing
- format-constrained heuristics
- matchup testing for narrow archetype sets

Not:

- "full MTG engine for everything" as an initial step

## Product Risk

The engine vision is powerful but dangerous because it can distort prioritization.

If treated as a headline goal too early, it can:

- delay market-fit learning
- pull effort away from collection and analytics
- create a constant temptation to overbuild infrastructure

## Recommendation

Position deck support as a core expansion of the collection product.

Position simulation / engine work as a future R&D branch with its own success
criteria, funding threshold, and technical program.
