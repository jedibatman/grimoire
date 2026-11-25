import type {
  PlaytestActionInput,
  PlaytestBlocker,
  PlaytestChoiceKey,
  PlaytestLegalAction,
  PlaytestPlayer,
  PlaytestReadiness,
  PlaytestSession,
} from '@/api'

// Copy and pure derivations for the playtest page. Every message here is fixed text or built
// from what the `p1` read model publishes; nothing names a hidden card.

/** The most opponents a table takes, in seats `p2` to `p4`. */
export const opponentSeats = 3

export const startedMessage = 'Playtest started. You are seat p1.'
export const endedMessage = 'This playtest has ended. Check readiness and start again.'
export const staleMessage = 'A selected deck changed, so this playtest ended. Check readiness and start again.'
export const conflictMessage = 'The playtest moved on before your action arrived. Review the table and try again.'
export const commandReusedMessage = 'That action was already sent as a different request. Review the table and try again.'
export const commandFailedMessage = 'The action could not be sent. Check your connection, then try again.'
export const commandUnconfirmedMessage =
  'The connection dropped before the answer arrived, so the table now shows where the game stands. Check it before you choose again.'
export const decksUnavailableCommandMessage = 'Decks are unavailable just now, so the action was not applied. Try again shortly.'
export const commanderOnlyMessage = 'The playtester supports Commander decks only.'
export const notReadyMessage = 'The table is not ready. Review the blockers, then check readiness again.'
export const startFailedMessage = 'The playtest could not start. Check your connection, then try again.'
export const readinessFailedMessage = 'Readiness could not be checked. Check your connection, then try again.'
export const catalogUnavailableMessage = 'The card catalog is unavailable, so readiness cannot be checked. Try again later.'
export const decksUnavailableMessage = 'Decks are unavailable, so readiness cannot be checked. Try again later.'
export const unsupportedChoiceMessage = 'This action needs a choice the playtester cannot offer yet.'

/** The capacity message, with the server's `Retry-After` when it gave one. */
export function capacityMessage(retryAfterSeconds: number | null): string {
  if (retryAfterSeconds === null) {
    return 'Too many playtests are running right now. Try again in a minute.'
  }
  const minutes = Math.ceil(retryAfterSeconds / 60)
  return minutes <= 1
    ? 'Too many playtests are running right now. Try again in a minute.'
    : `Too many playtests are running right now. Try again in ${String(minutes)} minutes.`
}

/** The unavailable message, by the rules shape state. */
export function unavailableCopy(state: 'absent' | 'incompatible'): { heading: string; body: string } {
  return state === 'absent'
    ? {
        heading: 'Playtesting Not Set Up',
        body: 'The database has no rules shape record, so migrate has not set up the playtest tables here. Run migrate, then check again.',
      }
    : {
        heading: 'Playtesting Not Readable',
        body: 'The rules shape record names a different version than this build expects. Run migrate, then check again.',
      }
}

const rejectedReasons: Readonly<Record<string, string>> = {
  nothing_to_advance: 'There is nothing for the AI seats to continue. Choose your next action.',
  illegal_action_id: 'That action is no longer available. Review the table and choose again.',
  unexpected_action_args: 'That action rejected an unexpected input.',
  engine_bound_action_arg: 'That action rejected an unexpected input.',
  unexpected_targets: 'That action rejected an unexpected input.',
  target_required: 'Choose a target, then try again.',
  target_player_required: 'Choose a target player, then try again.',
  illegal_target: 'That target is not a legal choice. Choose another.',
  invalid_target_player: 'That player is not a legal target. Choose another.',
  x_value_required: 'Choose a value for X, then try again.',
  invalid_x_value: 'That value for X is not available. Choose one of the listed values.',
  invalid_scry_choice: 'Choose whether to keep the card on top or put it on the bottom.',
  invalid_pay_life_choice: 'Choose whether to pay life.',
  insufficient_life: 'You do not have enough life to pay that cost.',
  insufficient_mana: 'You do not have enough mana for that action.',
  invalid_bottom_count: 'Choose exactly as many cards as you owe to the bottom.',
  duplicate_bottom_cards: 'Choose each card only once.',
  mana_color_choice_required: 'Choose a mana color, then try again.',
  invalid_mana_color: 'That color is not available. Choose one of the listed colors.',
  invalid_reveal_card_choice: 'That card cannot be revealed. Choose another, or do not reveal.',
  invalid_library_card_choice: 'That card cannot be found by this search. Choose another, or find nothing.',
  duplicate_attacker: 'Each creature can attack only one player.',
  duplicate_blocker: 'Each creature can block only one attacker.',
  multiple_blockers_unsupported: 'Only one creature can block each attacker.',
  attacker_tapped: 'A tapped creature cannot attack.',
  blocker_tapped: 'A tapped creature cannot block.',
  blocker_lacks_flying_or_reach: 'Only a creature with flying or reach can block a flying attacker.',
  land_play_limit_reached: 'You have already played a land this turn.',
  not_priority_player: 'It is not your priority.',
  not_main_phase: 'That action is only available in a main phase.',
  stack_not_empty: 'That action needs an empty stack.',
  summoning_sick: 'That creature has summoning sickness.',
  game_not_active: 'The game is over.',
}

/** The message for a `playtest-action-rejected` reason; an unknown code still says the action was rejected. */
export function rejectedMessage(reason: string | null): string {
  if (reason !== null && Object.hasOwn(rejectedReasons, reason)) {
    return rejectedReasons[reason] ?? ''
  }
  return 'The rules rejected that action. Review the table and choose again.'
}

/** What the AI seats did, said politely after each command. */
export function stopReasonMessage(stopReason: string | null, aiSteps: number, aiFailureReason: string | null = null): string {
  const steps = aiSteps === 1 ? '1 AI step' : `${String(aiSteps)} AI steps`
  switch (stopReason) {
    case null:
      return 'Your action was applied.'
    case 'human_choice':
      return aiSteps === 0 ? 'Your action was applied. Your choice is next.' : `Your action was applied, then ${steps}. Your choice is next.`
    case 'game_over':
      return 'The game is over.'
    case 'no_legal_actions':
      return 'No seat has a legal action, so the game cannot continue.'
    case 'budget_exhausted':
      return `The AI seats used their step budget (${steps}). Choose Continue to let them keep going.`
    case 'ai_failed':
      return `An AI seat could not act${aiFailureReason === null ? '' : ` (${humanize(aiFailureReason)})`}. Your action and the AI steps before it were applied.`
    default:
      return `The AI seats stopped: ${humanize(stopReason)}.`
  }
}

/** Continue is offered only after the AI seats used their whole budget. */
export function canContinue(session: PlaytestSession): boolean {
  return session.stopReason === 'budget_exhausted' && session.status !== 'finished'
}

export function humanize(token: string): string {
  const spaced = token.replace(/[_-]+/gu, ' ').trim()
  return spaced.length === 0 ? token : spaced.charAt(0).toUpperCase() + spaced.slice(1)
}

/** A seat's short name: `Seat 2 (p2)`. */
export function seatName(playerId: string): string {
  const match = /^p(\d+)$/u.exec(playerId)
  return match ? `Seat ${match[1] ?? ''} (${playerId})` : playerId
}

/** The seat and its deck, when the read model names the deck. */
export function playerLabel(player: Pick<PlaytestPlayer, 'playerId' | 'deckName'>): string {
  return player.deckName ? `${seatName(player.playerId)}, ${player.deckName}` : seatName(player.playerId)
}

/** The phase and step as words: "Beginning, upkeep". */
export function phaseLabel(session: PlaytestSession): string {
  const table = session.table
  if (table.setupPhase === 'mulligans') {
    return 'Opening hands (mulligans)'
  }
  return `Turn ${String(table.turnNumber)}, ${humanize(table.phase).toLowerCase()} phase, ${humanize(table.step).toLowerCase()} step`
}

/** An object `p1` can see: its name and the seat that controls it, when the read model says. */
interface VisibleObject {
  name: string
  controllerId: string | null
}

/** Every object `p1` can see, by identifier, for naming targets. */
function visibleObjects(session: PlaytestSession): Map<string, VisibleObject> {
  const objects = new Map<string, VisibleObject>()
  for (const player of session.players) {
    for (const card of [...(player.hand ?? []), ...player.graveyard, ...player.exile, ...player.command]) {
      if (card.name) {
        objects.set(card.id, { name: card.name, controllerId: card.controllerId })
      }
    }
    for (const permanent of player.battlefield) {
      if (permanent.card.name) {
        objects.set(permanent.card.id, { name: permanent.card.name, controllerId: permanent.card.controllerId })
      }
    }
  }
  for (const item of session.table.stack) {
    if (item.card?.name) {
      objects.set(item.id, { name: item.card.name, controllerId: item.controllerId })
    }
  }
  return objects
}

/** An object's name with its controller, so two objects of one name can be told apart. */
function controlledName(name: string, controllerId: string | null): string {
  return controllerId === null ? name : `${name}, controlled by ${seatName(controllerId)}`
}

/** The target an engine-bound action already carries in its identifier (`cast:<object>:target:<id>`). */
function boundTarget(action: PlaytestLegalAction, session: PlaytestSession): string | null {
  const marker = ':target:'
  const at = action.id.lastIndexOf(marker)
  if (at < 0) {
    return null
  }
  const target = action.id.slice(at + marker.length)
  if (session.players.some((player) => player.playerId === target)) {
    return seatName(target)
  }
  const object = visibleObjects(session).get(target)
  return object === undefined ? null : controlledName(object.name, object.controllerId)
}

/** The action as a command: "Play Island", "Cast Lightning Bolt targeting Seat 2 (p2)". */
export function actionLabel(action: PlaytestLegalAction, session: PlaytestSession): string {
  const name = action.objectName ?? 'a card'
  let label: string
  switch (action.type) {
    case 'keep_hand':
      label = 'Keep hand'
      break
    case 'mulligan':
      label = 'Take a mulligan'
      break
    case 'bottom_hand':
      label = 'Put cards from your hand on the bottom'
      break
    case 'draw':
      label = 'Draw a card'
      break
    case 'pass_priority':
      label = 'Pass priority'
      break
    case 'play_land':
      label = `Play ${name}`
      break
    case 'cast_spell':
      label = action.id.startsWith('cast_commander:') ? `Cast ${name} from the command zone` : `Cast ${name}`
      break
    case 'activate_mana_ability':
      label = `Tap ${name} for mana`
      break
    case 'activate_ability':
      label = `Activate ${name}`
      break
    case 'begin_combat':
      label = 'Begin combat'
      break
    case 'declare_attackers':
      label = 'Declare attackers'
      break
    case 'declare_blockers':
      label = 'Declare blockers'
      break
    case 'assign_combat_damage':
      label = 'Assign combat damage'
      break
    case 'choose_commander_zone':
      label = action.id.endsWith(':command') ? `Return ${name} to the command zone` : `Leave ${name} in the graveyard`
      break
    default:
      label = action.objectName ? `${humanize(action.type)}: ${action.objectName}` : humanize(action.type)
  }
  const target = boundTarget(action, session)
  return target === null ? label : `${label} targeting ${target}`
}

/**
 * How a published input is offered: native radios, a select, a number input, one radio group per
 * creature for combat rows, a checkbox group for cards put on the bottom, or not at all.
 */
export type ChoiceControl = 'radio' | 'select' | 'number' | 'rows' | 'cards' | 'none'

const choiceKeys: ReadonlySet<string> = new Set<PlaytestChoiceKey>([
  'targetObjectId',
  'targetPlayerId',
  'scryBottom',
  'payLife',
  'xValue',
  'manaColor',
  'revealCardId',
  'libraryCardId',
  'attackers',
  'blockers',
  'objectIds',
])

export function isChoiceKey(value: string | null): value is PlaytestChoiceKey {
  return value !== null && choiceKeys.has(value)
}

export function choiceControl(input: PlaytestActionInput): ChoiceControl {
  if (!isChoiceKey(input.choice)) {
    return 'none'
  }
  if (input.choice === 'xValue') {
    return 'number'
  }
  if (input.choice === 'targetObjectId') {
    return 'select'
  }
  if (input.choice === 'attackers' || input.choice === 'blockers') {
    return 'rows'
  }
  if (input.choice === 'objectIds') {
    return 'cards'
  }
  return 'radio'
}

/** The error for a checkbox group with the wrong number of cards checked: "Choose exactly 1 card." */
export function cardCountMessage(count: number): string {
  return `Choose exactly ${plural(count, 'card', 'cards')}.`
}

/**
 * The inputs the browser offers, and whether an undeclarable required input blocks the action.
 * An optional input with no published option is left out: there is nothing to choose, and
 * leaving it out is its only answer (a Snarl with no land to reveal, an attack with no creature
 * able to attack).
 */
export function actionChoices(action: PlaytestLegalAction): { inputs: PlaytestActionInput[]; blocked: boolean } {
  const inputs = action.inputs.filter((input) => choiceControl(input) !== 'none' && (input.required || input.options.length > 0))
  const blocked = action.inputs.some((input) => input.required && choiceControl(input) === 'none')
  return { inputs, blocked }
}

/** The question a choice asks. */
export function choiceLegend(input: PlaytestActionInput): string {
  switch (input.choice) {
    case 'targetObjectId':
      return 'Target permanent'
    case 'targetPlayerId':
      return 'Target player'
    case 'scryBottom':
      return 'Scry'
    case 'payLife':
      return 'Pay life'
    case 'xValue':
      return 'Value of X'
    case 'manaColor':
      return 'Mana color'
    case 'revealCardId':
      return 'Card to reveal'
    case 'libraryCardId':
      return 'Card to find'
    case 'attackers':
      return 'Attackers'
    case 'blockers':
      return 'Blockers'
    case 'objectIds':
      return 'Cards to put on the bottom'
    default:
      return humanize(input.key)
  }
}

/**
 * The words of the radio that sends no value, offered first, for an optional choice whose
 * absence is itself a choice: not revealing a card, or a search that finds nothing. Null for
 * every other input.
 */
export function noChoiceLabel(input: PlaytestActionInput): string | null {
  if (input.required) {
    return null
  }
  switch (input.choice) {
    case 'revealCardId':
      return "Don't reveal"
    case 'libraryCardId':
      return 'Find nothing'
    default:
      return null
  }
}

/**
 * The options a radio group shows. A library search lists one option per distinct card, the
 * first published copy of each, so twenty Forests read as one Forest; any copy finds the same
 * card. Every other input shows each published option.
 */
export function shownOptions(input: PlaytestActionInput): PlaytestActionInput['options'] {
  if (input.choice !== 'libraryCardId') {
    return input.options
  }
  const seen = new Set<string>()
  return input.options.filter((option) => {
    const details = option.details as Record<string, unknown> | null
    const cardId = details?.['card_id']
    const key = typeof cardId === 'string' ? `card:${cardId}` : `label:${option.label ?? option.id}`
    if (seen.has(key)) {
      return false
    }
    seen.add(key)
    return true
  })
}

/** One creature's radio group in an attack or block declaration: its rows, and the radio that declares none. */
export interface CombatRowGroup {
  creatureId: string
  legend: string
  noneLabel: string
  rows: { optionId: string; label: string }[]
}

/** The two identifiers of a published combat row, or null when its value is not a row. */
function combatRow(input: PlaytestActionInput, value: unknown): { creatureId: string; otherId: string } | null {
  if (typeof value !== 'object' || value === null) {
    return null
  }
  const row = value as Record<string, unknown>
  const [creatureKey, otherKey] = input.choice === 'blockers' ? ['blocker_id', 'attacker_id'] : ['attacker_id', 'defending_player_id']
  const creatureId = row[creatureKey]
  const otherId = row[otherKey]
  return typeof creatureId === 'string' && typeof otherId === 'string' ? { creatureId, otherId } : null
}

/**
 * The radio groups of an attack or block declaration, one per creature in published order, so
 * each creature can take at most one row: attack one player, or block one attacker. A group's
 * legend is the creature's name, numbered when two creatures share one; an attack row names
 * the defending seat, and a block row names the attacker and its controller.
 */
export function combatRowGroups(input: PlaytestActionInput, session: PlaytestSession | null = null): CombatRowGroup[] {
  const objects = session === null ? new Map<string, VisibleObject>() : visibleObjects(session)
  const groups: CombatRowGroup[] = []
  for (const option of input.options) {
    const row = combatRow(input, option.value)
    if (row === null) {
      continue
    }
    let group = groups.find((candidate) => candidate.creatureId === row.creatureId)
    if (group === undefined) {
      group = {
        creatureId: row.creatureId,
        legend: option.label ?? objects.get(row.creatureId)?.name ?? row.creatureId,
        noneLabel: input.choice === 'blockers' ? "Don't block" : "Don't attack",
        rows: [],
      }
      groups.push(group)
    }
    let label: string
    if (input.choice === 'blockers') {
      const attacker = objects.get(row.otherId)
      label = attacker === undefined ? row.otherId : controlledName(attacker.name, attacker.controllerId)
    } else {
      label = seatName(row.otherId)
    }
    group.rows.push({ optionId: option.id, label })
  }
  const counts = new Map<string, number>()
  for (const group of groups) {
    counts.set(group.legend, (counts.get(group.legend) ?? 0) + 1)
  }
  const numbered = new Map<string, number>()
  for (const group of groups) {
    if ((counts.get(group.legend) ?? 0) > 1) {
      const index = (numbered.get(group.legend) ?? 0) + 1
      numbered.set(group.legend, index)
      group.legend = `${group.legend} (${String(index)})`
    }
  }
  return groups
}

/**
 * A published option's words: its label, else its identifier as a seat or as words. A target
 * permanent also names its controller (from the option's `controller_id`, else from the table),
 * so two permanents of one name can be told apart.
 */
export function optionLabel(
  input: PlaytestActionInput,
  option: PlaytestActionInput['options'][number],
  session: PlaytestSession | null = null,
): string {
  if (input.choice === 'targetPlayerId') {
    const label = option.label ?? option.id
    return /^p\d+$/u.test(label) ? seatName(label) : label
  }
  const label = option.label ?? humanize(option.id)
  if (input.choice === 'manaColor') {
    // The engine publishes canonical color names ("green"); show them as words ("Green").
    return humanize(label)
  }
  if (input.choice !== 'targetObjectId') {
    return label
  }
  const details = option.details as Record<string, unknown> | null
  const published = details?.['controller_id'] ?? details?.['controllerId']
  const controllerId =
    typeof published === 'string' ? published : session === null ? null : (visibleObjects(session).get(option.id)?.controllerId ?? null)
  return controlledName(label, controllerId)
}

/** The published integer values of an X input, ascending. */
export function publishedNumbers(input: PlaytestActionInput): number[] {
  const values = input.options
    .map((option) => option.value as unknown)
    .filter((value): value is number => typeof value === 'number' && Number.isInteger(value))
  return [...new Set(values)].sort((left, right) => left - right)
}

/** "0, 1, 2, or 3". */
export function listWords(values: readonly (string | number)[]): string {
  const words = values.map(String)
  if (words.length <= 1) {
    return words.join('')
  }
  if (words.length === 2) {
    return `${words[0] ?? ''} or ${words[1] ?? ''}`
  }
  return `${words.slice(0, -1).join(', ')}, or ${words.at(-1) ?? ''}`
}

/** The readiness verdict, as one sentence. */
export function readinessSummary(readiness: PlaytestReadiness): string {
  if (readiness.ready) {
    return 'All selected decks are ready.'
  }
  const count = readiness.blockers.length + readiness.decks.reduce((total, deck) => total + deck.blockers.length, 0)
  return count === 1 ? 'The selected table is blocked by 1 problem.' : `The selected table is blocked by ${String(count)} problems.`
}

/** A blocker line: its message, with a count when more than one item is behind it. */
export function blockerText(blocker: PlaytestBlocker): string {
  return blocker.count > 1 ? `${blocker.message} (${String(blocker.count)})` : blocker.message
}

/** The opponents of a session, `p2` to `p4`, by deck, for starting again after it ended. */
export function sessionOpponents(session: PlaytestSession): string[] {
  return session.players
    .filter((player) => player.playerId !== 'p1')
    .sort((left, right) => left.seatIndex - right.seatIndex)
    .map((player) => player.deckId)
    .filter((deckId): deckId is string => typeof deckId === 'string')
}

/** The log line of one entry, as `p1` sees it. */
export function logLine(entry: { playerId: string; actionType: string }): string {
  return `${seatName(entry.playerId)}: ${humanize(entry.actionType)}`
}

export function plural(count: number, one: string, many: string): string {
  return `${String(count)} ${count === 1 ? one : many}`
}
