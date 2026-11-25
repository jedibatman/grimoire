## ADDED Requirements

### Requirement: Commander Command-Zone Choice After A State-Based Death
The rules library SHALL model the command-zone choice of rule 903.9a for a commander that a state-based action puts into a graveyard. A commander with lethal damage or zero toughness MUST go to its owner's graveyard with the same state-based-action event as any other creature, and the library MUST record a pending command-zone choice for it in the public commander state. While any choice is pending, the owner of the next choice, taken in APNAP order and then in the order the commanders died, MUST have exactly two legal actions of type `choose_commander_zone`, one returning the commander to the command zone and one leaving it in the graveyard, each with its object and destination bound by the engine; every other seat MUST have no legal action, and every other trusted action MUST fail with `commander_zone_choice_pending`. Applying a choice for any object other than the next choice's, by any player other than its owner, or for an object no longer in that owner's graveyard MUST fail with `commander_zone_choice_not_pending`. Returning MUST move the object to its owner's command zone with no damage, untapped, not summoning sick, and controlled by its owner; both choices MUST remove the pending entry and record a `commander_zone_chosen` event with the card, the commander designation, and the destination. Commander tax and commander damage MUST carry on unchanged. A player who loses MUST lose their pending choices, and a game that finishes MUST hold none. Adding the pending choices to the state model MUST change the engine version.

#### Scenario: A commander dies to lethal damage
- **WHEN** a state-based check finds a commander with lethal damage
- **THEN** the commander is in its owner's graveyard, the commander state records its pending choice, its owner has only the two `choose_commander_zone` actions, and no other seat has a legal action

#### Scenario: The owner returns the commander
- **WHEN** the owner applies the command-zone action
- **THEN** the commander is in the command zone with no damage, the choice is gone, priority resumes with the player who held it, and the commander can be cast again with its tax

#### Scenario: The owner leaves the commander in the graveyard
- **WHEN** the owner applies the graveyard action
- **THEN** the commander stays in the graveyard, the choice is gone, and play resumes

#### Scenario: Two commanders die at once
- **WHEN** one state-based check kills two players' commanders
- **THEN** the owner earlier in APNAP order chooses first, and the other owner chooses next

#### Scenario: A trusted caller acts past a pending choice
- **WHEN** a trusted caller applies any other action, or a choice for another object or as another player, while a choice is pending
- **THEN** the library refuses with `commander_zone_choice_pending` or `commander_zone_choice_not_pending` and the state is unchanged

## MODIFIED Requirements

### Requirement: Explicit Partial Conformance And Unsupported Behavior
The system SHALL NOT infer executable support from Oracle text classification, a provider-family label or registry membership alone, successful replay of unrelated actions, historical coverage status, or the presence of a card in a selected deck. A card SHALL be marked supported only when its normalized facts map to a current executable capability whose published ability/effect shape validates. This mapping MAY include an explicitly authored exact-name/status provider predicate. Missing catalog facts without an independent current provider claim, unclaimed cards, provider conflicts, identity mismatches, and invalid or partial capability shapes SHALL remain explicitly unsupported with machine-readable reasons. A `supported` capability SHALL mean only that the current authored shape passed the current executable gate; it SHALL NOT claim complete Oracle-text or comprehensive Magic conformance.

Coverage classification SHALL remain non-executable diagnostic data: detecting a mechanic requirement MUST NOT change card support. Deterministic scenario summaries SHALL identify unsupported and missing card IDs, caller-declared unsupported rules, snapshot/component versions, and catalog insufficiency. Published runtime blockers SHALL produce explicit error, deferred, or unsupported outcomes instead of silently approximating unimplemented behavior. Current explicit boundaries include the Commander zone-replacement choice for a destroy, sweep, exile, or counter effect, more than one blocker assigned to an attacker, and single-target-only target requirements; schema-recognized no-maximum-hand-size metadata is retained but does not currently enforce a hand-size rule.

#### Scenario: Classification detects mechanics in unsupported card text
- **WHEN** normalized card facts match one or more capability-requirement classifiers
- **THEN** the system reports deterministic requirement codes, categories, confidence, and source evidence while leaving the card unsupported

#### Scenario: A scenario includes missing or unsupported capability data
- **WHEN** a seat references a card absent from the capability bundle or marked unsupported, or the scenario declares an unsupported rule
- **THEN** the deterministic summary lists the missing and unsupported identifiers and rules and marks catalog insufficiency when applicable without claiming full conformance

#### Scenario: A supported effect requires a Commander zone-replacement choice
- **WHEN** a current destroy, exile, counter, or sweep transition would move a commander and the replacement choice is not modeled
- **THEN** the system returns or records the explicit commander-replacement blocker instead of choosing a destination or applying an approximation

#### Scenario: Combat assigns multiple blockers to one attacker
- **WHEN** a declaration assigns more than one blocker to the same attacker
- **THEN** the current kernel rejects the declaration as explicitly unsupported
