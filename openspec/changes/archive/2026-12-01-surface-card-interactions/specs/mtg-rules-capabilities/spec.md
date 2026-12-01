## ADDED Requirements

### Requirement: Closed Game Event Type Catalog
The rules library SHALL publish every event type it emits as one closed set of snake_case codes, and every event in a game's event list SHALL carry a type from that set. Library code MUST name an event type only through that set's constants. A test SHALL fail when library code emits a type outside the set, when a member of the set is emitted nowhere in the library, or when no test exercises a member.

#### Scenario: A seeded walk is checked against the catalog
- **WHEN** a seeded walk runs to its step cap
- **THEN** every event it produced has a type that is a member of the published set

#### Scenario: Library code names an unpublished event type
- **WHEN** library code emits an event whose type is a string literal or is not a constant of the published set
- **THEN** the code-set closure test fails and names the call site

#### Scenario: A published event type is never emitted
- **WHEN** the published set holds a type that no library code emits or no test exercises
- **THEN** the code-set reachability test fails and names the type

### Requirement: Complete Zone-Change, Damage, And Life Events
The rules library SHALL emit an `object_zone_changed` event for every move of a card object from one zone to another whose origin or destination is the battlefield, a graveyard, exile, the stack, or the command zone. The event SHALL carry the object identifier, the card identifier, the object's owner and its controller before the move, the origin zone, the destination zone, and a reason from a closed published set of zone-change reasons. An effect that moves or damages several objects SHALL emit one event per object, consecutively, before that effect's summary event. Three cases SHALL NOT emit `object_zone_changed`: moves between a library and a hand, which keep their existing events; the initial placement of objects at game creation; and the removal from the game of objects whose owner has lost, including a spell that leaves the stack with no owner to receive it, which has no destination zone and is represented by that player's loss event. A stack item that is not a card, such as a triggered or activated ability, is not a card object and emits none.

The library SHALL emit a `damage_dealt` event for every instance of damage greater than zero marked on a battlefield object or dealt to a player, combat and noncombat, carrying the damaged object with its card identifier and controller, or the damaged player, the amount, and whether it is combat damage. It SHALL emit `life_lost` or `life_gained` with the amount for every change to a player's life total other than a life payment, which keeps its `life_paid` event. A transition whose net effect changes a life total, raises an object's marked damage, or moves a card object as described above MUST NOT complete without a corresponding event. The existing summary events, including `capability_effect_applied` and `combat_damage_dealt`, SHALL remain. A test SHALL fail when a zone-change reason is produced nowhere in the library or no test exercises it.

#### Scenario: A targeted effect destroys a creature
- **WHEN** a destroy effect resolves against a creature that is not indestructible and is not a commander
- **THEN** one `object_zone_changed` event records that object moving from the battlefield to its owner's graveyard with the destroyed reason and its controller before the move, before the effect's `capability_effect_applied` event

#### Scenario: A sweeper destroys several creatures
- **WHEN** a destroy-all-creatures effect destroys three creatures
- **THEN** three consecutive `object_zone_changed` events are recorded, one per creature, each with the destroyed reason, before the effect's summary event

#### Scenario: A permanent spell resolves
- **WHEN** a creature spell is cast from a hand and resolves
- **THEN** one `object_zone_changed` event records the move from the hand to the stack with the cast reason, and a later one records the move from the stack to the battlefield with the resolved reason

#### Scenario: Lethal damage is applied by a state-based action
- **WHEN** a state-based check moves a lethally damaged creature to its owner's graveyard
- **THEN** an `object_zone_changed` event records the move with the lethal-damage reason

#### Scenario: A dead commander returns to the command zone
- **WHEN** a commander's owner chooses the command zone for their commander that a state-based action put into the graveyard
- **THEN** one `object_zone_changed` event records the move from the graveyard to the command zone with the returned-to-command-zone reason and a player-action cause naming that owner and the commander's object and card, before the `commander_zone_chosen` event

#### Scenario: A dead commander stays in the graveyard
- **WHEN** a commander's owner chooses the graveyard for their commander that a state-based action put there
- **THEN** the `commander_zone_chosen` event is recorded and no `object_zone_changed` event is

#### Scenario: An effect deals damage to a player
- **WHEN** a damage effect resolves against a player for 3
- **THEN** a `damage_dealt` event for 3 naming that player and a `life_lost` event for 3 are recorded

#### Scenario: An unblocked attacker deals combat damage
- **WHEN** an unblocked attacker with power 2 deals combat damage to the defending player
- **THEN** a `damage_dealt` event marked as combat damage and a `life_lost` event for 2 are recorded along with the existing `combat_damage_dealt` event

#### Scenario: An attacker with no power deals no damage
- **WHEN** an unblocked attacker with power 0 reaches the combat damage step
- **THEN** no `damage_dealt` or `life_lost` event is recorded for it

#### Scenario: A mass damage effect damages each creature
- **WHEN** a dynamic damage effect resolves with four creatures on the battlefield
- **THEN** four consecutive `damage_dealt` events are recorded before the effect's summary event, one per creature, each for 4 and each naming that creature's card and controller

#### Scenario: A card is drawn
- **WHEN** a player draws a card from their library
- **THEN** the existing `card_drawn` event is recorded and no `object_zone_changed` event is

#### Scenario: A player loses with permanents on the battlefield
- **WHEN** a player loses the game while owning objects on the battlefield
- **THEN** the loss event is recorded and no `object_zone_changed` event is recorded for those objects

#### Scenario: A zone-change reason is never produced
- **WHEN** the published reasons hold a member that no library code produces or no test exercises
- **THEN** the reason reachability test fails and names the member

### Requirement: Event Cause Attribution
Every game event SHALL carry a cause: a typed record whose kind comes from a closed published set that distinguishes setup, a player action, a cost payment, a mana ability, a resolving stack item, combat, a turn rule, and a state-based action. A cause SHALL carry the controlling player of whatever produced the event when one exists, and:

- a stack-item cause SHALL carry the stack item identifier, the source object and card identifiers when the item has a source, the effect kind that produced the event when one did, and the ability index when the item is an ability;
- a mana-ability cause SHALL carry the source object and card, the ability index, and the effect kind when an effect of the ability produced the event;
- a cost cause SHALL carry the object and card being cast, activated, or played, and, for a payment a land makes as it enters, the kind of the land's effect that asks for it;
- a combat cause on a damage or life event SHALL carry the object and card that dealt the damage;
- a turn-rule cause SHALL carry the source object, card, and effect kind when a static effect of a permanent produced the event;
- an event that puts a triggered ability on the stack SHALL carry the cause of the transition that triggered it.

The game state SHALL record, on each battlefield object, the cause of the most recent damage marked on it, and SHALL clear that record when the object's damage is removed or the object leaves the battlefield. It SHALL record, on each player, the cause of that player's most recent life loss, including a life payment. "Most recent" means the last instance the engine applied, in its deterministic application order. A state-based action that destroys a creature for lethal damage, or makes a player lose for a life total of zero or less, SHALL carry that recorded cause as its origin. An origin SHALL NOT itself carry an origin. A loss to commander damage SHALL carry as its origin a combat cause naming the commander that dealt the damage. A state-based action for zero toughness, an invalid attachment, or a draw from an empty library SHALL carry no origin. The cause is part of the event's canonical encoding and hash, and the recorded causes are part of the state's canonical encoding and hash. A test SHALL fail when a cause kind is produced nowhere in the library or no test exercises it.

#### Scenario: A spell's effect is applied
- **WHEN** a spell resolves and one of its effects is applied
- **THEN** each event that effect produced carries a stack-item cause naming the stack item, the spell's source object and card, its controller, and that effect's kind

#### Scenario: A mana ability damages its controller
- **WHEN** a mana ability whose effect deals 1 damage to its controller is activated
- **THEN** the `damage_dealt` and `life_lost` events carry a mana-ability cause naming the source object, its card, and the damage effect, and the player's recorded life-loss cause is that cause

#### Scenario: A creature dies to damage from a spell
- **WHEN** a damage effect marks lethal damage on a creature and the following state-based check destroys it
- **THEN** every event the state-based check records for that death carries a cause with the state-based-action kind and an origin naming the spell's stack item, source card, controller, and damage effect

#### Scenario: A creature dies to combat damage
- **WHEN** combat damage marks lethal damage on a blocking creature and the state-based check destroys it
- **THEN** every event the check records for that death carries an origin with the combat kind naming the attacking object, its card, and its controller

#### Scenario: A player loses to burn
- **WHEN** a damage effect reduces a player's life total to zero and the state-based check makes that player lose
- **THEN** the loss event's origin names the stack item, source card, and effect that caused the last life loss

#### Scenario: A creature dies to zero toughness
- **WHEN** a state-based check moves a creature with toughness zero to its owner's graveyard
- **THEN** the event's cause has the state-based-action kind and no origin

#### Scenario: Damage wears off
- **WHEN** a damaged creature survives until its marked damage is removed
- **THEN** its recorded damage cause is cleared with the damage

#### Scenario: An enters trigger is put on the stack
- **WHEN** a permanent spell resolves and its enters-the-battlefield trigger is put on the stack
- **THEN** the trigger's stack event carries a stack-item cause naming the resolving spell's stack item, equal to the cause of that permanent's move to the battlefield

#### Scenario: A walk's events are checked for causes
- **WHEN** a seeded walk runs to its step cap
- **THEN** every event carries a cause whose kind is a member of the published set; every stack-item cause names a stack item; every mana-ability cause names a source object, a card, and an ability index; every cost cause names an object and a card; every combat cause on a `damage_dealt`, `life_lost`, or `life_gained` event names an object and a card; and no origin carries an origin

#### Scenario: A sacrifice cost is paid
- **WHEN** a player activates an ability whose cost sacrifices its source
- **THEN** the sacrificed object's `object_zone_changed` event has the sacrificed reason and carries a cost cause naming that player, the source object, and its card, and no stack item

#### Scenario: A land pays life as it enters
- **WHEN** a player plays a land that enters untapped by paying life and pays it
- **THEN** the `life_paid` event carries a cost cause naming the land, its card, and the land's pay-life effect kind, and the player's recorded life-loss cause is that cause

#### Scenario: A player pays their last life
- **WHEN** a life payment reduces a player's life total to zero and the state-based check makes that player lose
- **THEN** the loss event's origin has the cost kind and names the object and card the payment was for

#### Scenario: A static effect untaps permanents
- **WHEN** a permanent's static untap effect untaps its controller's artifacts during another player's untap step
- **THEN** the `permanents_untapped` event carries a turn-rule cause naming that permanent, its card, its controller, and the static untap effect kind

#### Scenario: An unblocked attacker's damage names the attacker
- **WHEN** an unblocked attacker deals combat damage to the defending player
- **THEN** the damage and life-loss events carry a combat cause naming the attacking object, its card, and its controller

#### Scenario: A player loses to commander damage
- **WHEN** combat damage from a commander brings a player to 21 or more damage from that commander and the player loses
- **THEN** the loss event's origin has the combat kind and names that commander's object and card

#### Scenario: A cause kind is never produced
- **WHEN** the published cause kinds hold a member that no library code produces or no test exercises
- **THEN** the cause-kind reachability test fails and names the member

### Requirement: Declared Interaction Signatures
The rules library SHALL publish a pure function that returns, for any executable ability or effect record, its interaction signature: a set of entries, each pairing an interaction category with a subject, and the event types that the ability or effect itself can emit when applied. Categories and subjects SHALL each come from a closed published set. The subject says what an entry acts on: the source object itself, the source's controller or that player's objects, the object the source is attached to, a chosen target or player, or everything in a scope. Emitted event types SHALL be members of the event type catalog, SHALL be fixed per ability or effect kind, and SHALL exclude any event a later state-based check produces and four bookkeeping event types: `capability_effect_applied`, `capability_effect_deferred`, and `mana_ability_effect_applied`, which summarize or defer an effect, and `triggered_ability_put_on_stack`. Emitted types are an upper bound that is also reachable: a test SHALL fail when a kind's signature names an event type that no application of that kind produces in the tests.

The function SHALL be total over the closed ability and effect hierarchies: a test SHALL fail when an ability or effect kind has no declared signature, or when a category or subject is produced by no kind and by no profile rule. Entries MAY depend on the record's target kind, recipient, keyword, and optional life-gain fields, and a signature MAY be empty for a kind that produces no interaction. An activated or triggered ability's signature SHALL be the union of its effects' signatures, and a mana ability's signature SHALL be that union plus its own mana-production entry and activation event. Every event whose cause names an effect kind SHALL have a type that the kind's signature emits, or be one of the bookkeeping types above.

Signatures SHALL be derived from the executable records alone. They MUST NOT read Oracle text, classifier requirements, popularity or decklist data, a clock, or any state outside their argument, and declaring or changing a signature MUST NOT change what the engine executes, whether a card is supported, or any state or event hash.

#### Scenario: A targeted destroy effect is asked for its signature
- **WHEN** the signature function is given a destroy effect
- **THEN** it returns one entry, the removal category with the chosen subject, and names `object_zone_changed` among its emitted event types

#### Scenario: A sweeper is asked for its signature
- **WHEN** the signature function is given a destroy-all-creatures effect that gains its controller life per creature
- **THEN** it returns the removal category with the everything subject and the life-gain category with the controller subject

#### Scenario: A damage effect's signature depends on its fields
- **WHEN** the signature function is given a damage effect that may target any target, and a damage effect from a mana ability whose recipient is its controller
- **THEN** the first returns the removal and life-loss categories with the chosen subject, and the second returns only the life-loss category with the controller subject

#### Scenario: An Aura's modifier names the attached object
- **WHEN** the signature function is given a continuous power and toughness modifier that applies to the attached host
- **THEN** it returns the stat-modification category with the attached-object subject

#### Scenario: A triggered ability carries its effect's signature
- **WHEN** the signature function is given a triggered ability whose effect draws its controller a card
- **THEN** it returns the card-advantage category with the controller subject

#### Scenario: A new effect kind is added without a signature
- **WHEN** a sealed effect record is added to the hierarchy and no signature is declared for it
- **THEN** the signature totality test fails and names the kind

#### Scenario: A structural effect has no interaction
- **WHEN** the signature function is given an enters-tapped effect
- **THEN** it returns a signature with no entries

#### Scenario: A walk's effect events are checked against signatures
- **WHEN** a seeded walk runs to its step cap
- **THEN** every event whose cause names an effect kind has a type that kind's signature emits, or is one of the bookkeeping types

#### Scenario: A signature names an event type its kind never produces
- **WHEN** a kind's signature lists an emitted event type that no application of that kind produces in the tests
- **THEN** the emits reachability test fails and names the kind and the type

#### Scenario: A category or subject is never produced
- **WHEN** the published categories or subjects hold a member that no signature and no profile rule produces
- **THEN** the vocabulary reachability test fails and names the member

### Requirement: Diagnostic Card Interaction Profiles
The rules library SHALL build, for every card in a capability bundle, a card interaction profile: the card identifier, its support status, the count of signature entries per category and subject across the card's executable abilities and effects, and the union of the event types they emit. An effect that belongs to an ability SHALL be counted once, through that ability's signature. A supported card whose card types are known and do not include land, and that has a mana ability or an effect that searches a library for a land, SHALL also have one entry for the ramp category with the controller subject; no ability or effect signature carries that category. A card that is not supported SHALL have a profile with no entries and no emitted types that still names the card and its status. Profiles for a bundle SHALL be returned in ordinal order of card identifier, with entries in ordinal order of category name and then subject name, so that the same bundle always yields equal profiles.

Profiles SHALL be diagnostic data: building them MUST NOT mutate the bundle or its digest, change support, or affect legal actions, events, or state hashes. A profile describes only the card's current executable capability, not its Oracle text.

#### Scenario: A removal spell is profiled
- **WHEN** profiles are built for a bundle that holds a supported spell whose one effect destroys a target creature
- **THEN** that card's profile holds one entry, the removal category with the chosen subject and a count of one, and lists `object_zone_changed` among its emitted event types

#### Scenario: A mana rock and a land are profiled
- **WHEN** profiles are built for a bundle that holds a supported artifact with a mana ability and a supported basic land
- **THEN** the artifact's profile holds the mana-production and ramp categories, and the land's profile holds mana production without ramp

#### Scenario: A fetch land is profiled
- **WHEN** profiles are built for a bundle that holds a supported land whose ability searches for a land
- **THEN** its profile holds the land-search category without ramp

#### Scenario: A card with unknown card types is profiled
- **WHEN** profiles are built for a bundle that holds a supported card with a mana ability and no recorded card types
- **THEN** its profile holds mana production without ramp

#### Scenario: An unsupported card is profiled
- **WHEN** profiles are built for a bundle that holds an unsupported card
- **THEN** that card's profile has no entries and no emitted types, and names its identifier and unsupported status

#### Scenario: Profiles are built twice
- **WHEN** profiles are built twice from the same bundle
- **THEN** both results are equal and in the same order, and the bundle's digest is unchanged

#### Scenario: Building profiles does not affect a game
- **WHEN** profiles are built from the bundle of a game in progress
- **THEN** that game's legal actions and state hash are unchanged
