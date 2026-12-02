/**
 * Playtest wire records for the playtest feature's Vitest suites, in the generated contract's
 * shape, so a test overrides only the fields it is about. The inputs mirror what the rules engine
 * publishes (key, browser choice, kind, options). No app code imports this module.
 */
import type {
  PlaytestActionInput,
  PlaytestLegalAction,
  PlaytestObject,
  PlaytestPlayer,
  PlaytestReadiness,
  PlaytestSession,
  PlaytestSetup,
} from '@/api'

export const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
export const deckId = '90000000-0000-4000-8000-000000000001'
export const opponentIds = [
  '90000000-0000-4000-8000-000000000002',
  '90000000-0000-4000-8000-000000000003',
  '90000000-0000-4000-8000-000000000004',
] as const
export const spareOpponentId = '90000000-0000-4000-8000-000000000005'
export const otherDeckId = '90000000-0000-4000-8000-000000000009'
export const sessionId = 'AbCdEfGhIjKlMnOpQrStUv'
export const otherSessionId = 'ZyXwVuTsRqPoNmLkJiHgFe'

const opponentNames = ['Opponent A', 'Opponent B', 'Opponent C'] as const

function summary(id: string, name: string, format = 'commander') {
  return { id, name, format, insertedAt: '2026-11-20T10:00:00Z', updatedAt: '2026-11-21T10:00:00Z' }
}

export function setup(overrides: Partial<PlaytestSetup> = {}): PlaytestSetup {
  return {
    deck: summary(deckId, 'Bear Tribe'),
    supported: true,
    opponentCandidates: [
      summary(opponentIds[0], opponentNames[0]),
      summary(opponentIds[1], opponentNames[1]),
      summary(opponentIds[2], opponentNames[2]),
      summary(spareOpponentId, 'Opponent D'),
    ],
    ...overrides,
  }
}

const facts: PlaytestReadiness['facts'] = {
  sessionFingerprint: 'session-fp',
  snapshotDigest: 'snapshot-digest',
  rulesetStatus: 'completed',
  rulesetVersion: 'e2e-1',
  banlistSnapshotId: '91000000-0000-4000-8000-000000000001',
  banlistStatus: 'completed',
  banlistUnresolvedEntryCount: 0,
  catalogReady: true,
  capabilityBundleVersion: 'capabilities-a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90',
  unsupportedCardCount: 0,
}

function deckReadiness(id: string, name: string, playerId: string, blockers: PlaytestReadiness['blockers'] = []) {
  return {
    deckId: id,
    deckName: name,
    format: 'commander',
    playerId,
    controller: playerId === 'p1' ? 'human' : 'ai',
    ready: blockers.length === 0,
    validationStatus: blockers.length === 0 ? 'valid' : 'invalid',
    blockers,
  }
}

export function readyReport(): PlaytestReadiness {
  return {
    ready: true,
    blockers: [],
    decks: [
      deckReadiness(deckId, 'Bear Tribe', 'p1'),
      deckReadiness(opponentIds[0], opponentNames[0], 'p2'),
      deckReadiness(opponentIds[1], opponentNames[1], 'p3'),
      deckReadiness(opponentIds[2], opponentNames[2], 'p4'),
    ],
    facts,
  }
}

function blocker(scope: string, code: string, message: string, deck: { id: string; name: string } | null = null, count = 1) {
  return { scope, deckId: deck?.id ?? null, deckName: deck?.name ?? null, code, message, count, details: {} }
}

/** A table blocked the way an empty deck and an unset ruleset block it. */
export function blockedReport(): PlaytestReadiness {
  const human = { id: deckId, name: 'Bear Tribe' }
  const unsupported = { id: opponentIds[1], name: opponentNames[1] }
  return {
    ready: false,
    blockers: [
      blocker('table', 'ruleset_missing', 'Ruleset missing'),
      blocker('table', 'banlist_snapshot_missing', 'Banlist missing'),
    ],
    decks: [
      deckReadiness(deckId, 'Bear Tribe', 'p1', [
        blocker('deck', 'commander_missing', 'Commander missing', human),
        blocker('deck', 'deck_size', 'Deck size', human),
      ]),
      deckReadiness(opponentIds[0], opponentNames[0], 'p2'),
      deckReadiness(opponentIds[1], opponentNames[1], 'p3', [
        blocker('deck', 'unsupported_card_capabilities', 'Unsupported cards', unsupported, 2),
      ]),
      deckReadiness(opponentIds[2], opponentNames[2], 'p4'),
    ],
    facts: { ...facts, rulesetStatus: null, rulesetVersion: null, banlistStatus: null, unsupportedCardCount: 2 },
  }
}

export function card(overrides: Partial<PlaytestObject> & Pick<PlaytestObject, 'id'>): PlaytestObject {
  return {
    cardId: 'island',
    name: 'Island',
    ownerId: 'p1',
    controllerId: 'p1',
    zone: 'hand',
    commanderDesignationId: null,
    attachedToId: null,
    tapped: false,
    summoningSick: false,
    damage: 0,
    typeLine: 'Basic Land — Island',
    manaCost: null,
    power: null,
    toughness: null,
    ...overrides,
  }
}

function player(playerId: string, seatIndex: number, deck: { id: string; name: string }, hand: PlaytestObject[] | null): PlaytestPlayer {
  return {
    playerId,
    seatIndex,
    deckId: deck.id,
    deckName: deck.name,
    controller: playerId === 'p1' ? 'human' : 'ai',
    life: 40,
    hasLost: false,
    libraryCount: 92,
    handCount: 7,
    hand,
    battlefield: [],
    graveyard: [],
    exile: [],
    command: [
      card({
        id: `${playerId}:command:0`,
        cardId: 'grizzly-bears',
        name: 'Grizzly Bears',
        ownerId: playerId,
        controllerId: playerId,
        zone: 'command',
        commanderDesignationId: `${playerId}-commander`,
        typeLine: 'Legendary Creature — Bear',
        manaCost: '{1}{U}',
        power: 2,
        toughness: 2,
      }),
    ],
    commanderDamage: [],
  }
}

export function action(overrides: Partial<PlaytestLegalAction> & Pick<PlaytestLegalAction, 'id' | 'type'>): PlaytestLegalAction {
  return { objectName: null, args: {}, inputs: [], costs: [], ...overrides }
}

export function input(overrides: Partial<PlaytestActionInput> & Pick<PlaytestActionInput, 'key' | 'kind'>): PlaytestActionInput {
  return { choice: null, required: false, min: null, max: null, options: [], ...overrides }
}

function option(
  id: string,
  value: unknown,
  label: string | null = null,
  details: Record<string, unknown> = {},
): PlaytestActionInput['options'][number] {
  return { id, label, value: value as Record<string, never>, details: details as Record<string, never> }
}

/** A declare-attackers row: the attacker and the seat it attacks, as the engine publishes it. */
function attackRow(attackerId: string, name: string, defendingPlayerId: string): PlaytestActionInput['options'][number] {
  return option(`${attackerId}:attacks:${defendingPlayerId}`, { attacker_id: attackerId, defending_player_id: defendingPlayerId }, name)
}

/** The published inputs the rules engine offers, one per browser choice kind. */
export const inputs = {
  payLife: input({
    key: 'pay_life',
    choice: 'payLife',
    kind: 'boolean',
    options: [option('false', false, 'Do not pay 2 life'), option('true', true, 'Pay 2 life')],
  }),
  scryBottom: input({
    key: 'scry_bottom',
    choice: 'scryBottom',
    kind: 'boolean',
    options: [option('keep_on_top', false, 'Keep on top'), option('put_on_bottom', true, 'Put on bottom')],
  }),
  targetPlayer: input({
    key: 'target_player_id',
    choice: 'targetPlayerId',
    kind: 'player',
    required: true,
    options: [option('p2', 'p2', 'p2'), option('p3', 'p3', 'p3')],
  }),
  targetObject: input({
    key: 'target_object_id',
    choice: 'targetObjectId',
    kind: 'object_id',
    required: true,
    options: [
      option('p1:battlefield:4', 'p1:battlefield:4', 'Voltaic Key'),
      option('p1:battlefield:5', 'p1:battlefield:5', 'Sol Ring', { controller_id: 'p1', tapped: false }),
      option('p2:battlefield:1', 'p2:battlefield:1', 'Sol Ring', { controller_id: 'p2', tapped: true }),
    ],
  }),
  xValue: input({
    key: 'x_value',
    choice: 'xValue',
    kind: 'integer',
    required: true,
    min: 0,
    max: 2,
    options: [option('0', 0, '0'), option('1', 1, '1'), option('2', 2, '2')],
  }),
  manaColor: input({
    key: 'color',
    choice: 'manaColor',
    kind: 'mana_color',
    required: true,
    options: [option('blue', 'blue', 'blue'), option('green', 'green', 'green')],
  }),
  revealCard: input({
    key: 'reveal_card_id',
    choice: 'revealCardId',
    kind: 'object_id',
    options: [
      option('p1:hand:1', 'p1:hand:1', 'Forest', { card_id: 'forest', type_line: 'Basic Land — Forest' }),
      option('p1:hand:4', 'p1:hand:4', 'Island', { card_id: 'island', type_line: 'Basic Land — Island' }),
    ],
  }),
  libraryCard: input({
    key: 'library_card_id',
    choice: 'libraryCardId',
    kind: 'library_card',
    options: [
      option('p1:library:3', 'p1:library:3', 'Forest', { card_id: 'forest', type_line: 'Basic Land — Forest' }),
      option('p1:library:7', 'p1:library:7', 'Forest', { card_id: 'forest', type_line: 'Basic Land — Forest' }),
      option('p1:library:9', 'p1:library:9', 'Island', { card_id: 'island', type_line: 'Basic Land — Island' }),
    ],
  }),
  attackers: input({
    key: 'attackers',
    choice: 'attackers',
    kind: 'attackers',
    min: 0,
    max: 2,
    options: [
      attackRow('p1:battlefield:7', 'Grizzly Bears', 'p2'),
      attackRow('p1:battlefield:7', 'Grizzly Bears', 'p3'),
      attackRow('p1:battlefield:8', 'Grizzly Bears', 'p2'),
      attackRow('p1:battlefield:8', 'Grizzly Bears', 'p3'),
    ],
  }),
  blockers: input({
    key: 'blockers',
    choice: 'blockers',
    kind: 'blockers',
    min: 0,
    max: 1,
    options: [
      option('p1:battlefield:7:blocks:p2:battlefield:0', { blocker_id: 'p1:battlefield:7', attacker_id: 'p2:battlefield:0' }, 'Grizzly Bears'),
      option('p1:battlefield:7:blocks:p3:battlefield:0', { blocker_id: 'p1:battlefield:7', attacker_id: 'p3:battlefield:0' }, 'Grizzly Bears'),
    ],
  }),
  bottomHand: input({
    key: 'object_ids',
    choice: 'objectIds',
    kind: 'object_ids',
    required: true,
    min: 2,
    max: 2,
    options: [option('p1:hand:0', 'p1:hand:0', 'Island'), option('p1:hand:1', 'p1:hand:1', 'Forest'), option('p1:hand:2', 'p1:hand:2', 'Plains')],
  }),
  // A required input no browser choice carries, as a future engine input would arrive.
  unoffered: input({
    key: 'secret_choice',
    choice: null,
    kind: 'secret_choice',
    required: true,
    options: [],
  }),
}

/** A live session at its first choice: keep or mulligan, with `p1`'s hand and the opponents' counts. */
export function session(overrides: Partial<PlaytestSession> = {}): PlaytestSession {
  return {
    sessionId,
    status: 'waiting',
    sessionFingerprint: 'session-fp',
    stateHash: 'state-1',
    stopReason: null,
    table: {
      turnNumber: 1,
      phase: 'beginning',
      step: 'upkeep',
      activePlayerId: 'p1',
      priorityPlayerId: 'p1',
      setupPhase: 'mulligans',
      startingPlayerId: 'p1',
      combatPhase: 'none',
      stack: [],
    },
    commanders: [],
    players: [
      player('p1', 0, { id: deckId, name: 'Bear Tribe' }, [card({ id: 'p1:hand:0' }), card({ id: 'p1:hand:1' })]),
      player('p2', 1, { id: opponentIds[0], name: opponentNames[0] }, null),
      player('p3', 2, { id: opponentIds[1], name: opponentNames[1] }, null),
      player('p4', 3, { id: opponentIds[2], name: opponentNames[2] }, null),
    ],
    legalActions: [action({ id: 'keep_hand', type: 'keep_hand' }), action({ id: 'mulligan', type: 'mulligan' })],
    actionLog: [],
    ...overrides,
  }
}

/** The session after a keep: precombat main with a land to play. */
export function mainPhase(overrides: Partial<PlaytestSession> = {}): PlaytestSession {
  const base = session()
  return {
    ...base,
    stateHash: 'state-2',
    stopReason: 'human_choice',
    table: { ...base.table, setupPhase: 'complete', phase: 'main', step: 'precombat_main' },
    legalActions: [
      action({ id: 'play_land:p1:hand:0', type: 'play_land', objectName: 'Island' }),
      action({ id: 'pass_priority', type: 'pass_priority' }),
    ],
    actionLog: [
      { index: 0, playerId: 'p1', actionId: 'keep_hand', actionType: 'keep_hand', stateHashBefore: 'state-1', stateHashAfter: 'state-1b', public: {}, private: {} },
      { index: 1, playerId: 'p2', actionId: 'keep_hand', actionType: 'keep_hand', stateHashBefore: 'state-1b', stateHashAfter: 'state-2', public: {}, private: {} },
    ],
    ...overrides,
  }
}

/** A session whose actions offer every browser choice kind, and one the browser cannot complete. */
export function choiceSession(overrides: Partial<PlaytestSession> = {}): PlaytestSession {
  return mainPhase({
    stateHash: 'state-choices',
    legalActions: [
      action({ id: 'play_land:p1:hand:3', type: 'play_land', objectName: 'Hallowed Fountain', inputs: [inputs.payLife] }),
      action({ id: 'activate:p1:battlefield:4:0', type: 'activate_ability', objectName: 'Voltaic Key', inputs: [inputs.targetObject] }),
      action({ id: 'cast:p1:hand:6', type: 'cast_spell', objectName: 'Stroke of Genius', inputs: [inputs.xValue] }),
      action({ id: 'cast:p1:hand:2:target:p2', type: 'cast_spell', objectName: 'Lightning Bolt' }),
      action({ id: 'bottom_hand', type: 'bottom_hand', inputs: [inputs.bottomHand] }),
      action({ id: 'activate:p1:battlefield:5:0', type: 'activate_ability', objectName: 'Puzzle Box', inputs: [inputs.unoffered] }),
      action({ id: 'pass_priority', type: 'pass_priority' }),
    ],
    ...overrides,
  })
}

/** A tap of Command Tower that asks for a mana color, and a Vineglimmer Snarl play that may reveal a land. */
export function manaSession(overrides: Partial<PlaytestSession> = {}): PlaytestSession {
  return mainPhase({
    stateHash: 'state-mana',
    legalActions: [
      action({ id: 'activate_mana:p1:battlefield:0:0', type: 'activate_mana_ability', objectName: 'Command Tower', inputs: [inputs.manaColor] }),
      action({ id: 'play_land:p1:hand:2', type: 'play_land', objectName: 'Vineglimmer Snarl', inputs: [inputs.revealCard] }),
      action({ id: 'pass_priority', type: 'pass_priority' }),
    ],
    ...overrides,
  })
}

/** A permanent on a seat's battlefield, as `p1` sees it. */
function permanent(id: string, name: string, controllerId: string): PlaytestSession['players'][number]['battlefield'][number] {
  return {
    card: card({ id, cardId: name.toLowerCase().replace(/\s+/gu, '-'), name, ownerId: controllerId, controllerId, zone: 'battlefield', typeLine: 'Creature', power: 2, toughness: 2 }),
    power: 2,
    toughness: 2,
    keywords: [],
    isModified: false,
  }
}

/**
 * Combat and a search: two Grizzly Bears that may each attack Seat 2 or Seat 3, one that may
 * block either seat's attacking Ember Imp, and a Terramorphic Expanse search of the library.
 * The real engine offers a declaration alone; the actions share one table here for the form.
 */
export function combatSession(overrides: Partial<PlaytestSession> = {}): PlaytestSession {
  const battlefields: Record<string, PlaytestSession['players'][number]['battlefield']> = {
    p1: [permanent('p1:battlefield:7', 'Grizzly Bears', 'p1'), permanent('p1:battlefield:8', 'Grizzly Bears', 'p1')],
    p2: [permanent('p2:battlefield:0', 'Ember Imp', 'p2')],
    p3: [permanent('p3:battlefield:0', 'Ember Imp', 'p3')],
  }
  return mainPhase({
    stateHash: 'state-combat',
    players: mainPhase().players.map((player) => ({ ...player, battlefield: battlefields[player.playerId] ?? [] })),
    legalActions: [
      action({ id: 'declare_attackers', type: 'declare_attackers', inputs: [inputs.attackers] }),
      action({ id: 'declare_blockers', type: 'declare_blockers', inputs: [inputs.blockers] }),
      action({ id: 'activate:p1:battlefield:2:0', type: 'activate_ability', objectName: 'Terramorphic Expanse', inputs: [inputs.libraryCard] }),
    ],
    ...overrides,
  })
}

/** A pass with a resolution choice on top of the stack: the Bojuka Bog player target or a temple scry. */
export function resolutionSession(choice: 'targetPlayer' | 'scryBottom'): PlaytestSession {
  return mainPhase({
    stateHash: `state-${choice}`,
    legalActions: [action({ id: 'pass_priority', type: 'pass_priority', inputs: [inputs[choice]] })],
  })
}
