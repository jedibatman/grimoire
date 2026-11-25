import { afterEach, describe, expect, it } from 'vitest'

import { playtestStorageKey, readHandle, removeHandle, writeHandle } from './handle'
import {
  actionChoices,
  actionLabel,
  canContinue,
  capacityMessage,
  cardCountMessage,
  choiceControl,
  choiceLegend,
  combatRowGroups,
  noChoiceLabel,
  optionLabel,
  publishedNumbers,
  rejectedMessage,
  sessionOpponents,
  shownOptions,
  stopReasonMessage,
} from './presentation'
import { action, card, choiceSession, combatSession, deckId, input, inputs, mainPhase, opponentIds, sessionId } from './testing/fixtures'

afterEach(() => {
  window.sessionStorage.clear()
})

describe('playtest handle', () => {
  it('stores exactly the deck and the session handle, and reads it back', () => {
    writeHandle({ deckId, sessionId })
    expect(JSON.parse(window.sessionStorage.getItem(playtestStorageKey) ?? '')).toEqual({ deckId, sessionId })
    expect(readHandle()).toEqual({ deckId, sessionId })
    removeHandle()
    expect(window.sessionStorage.length).toBe(0)
  })

  it('removes an entry that is not exactly a deck UUID and a 22-character handle', () => {
    for (const value of [
      'not json',
      JSON.stringify([deckId, sessionId]),
      JSON.stringify({ deckId }),
      JSON.stringify({ deckId, sessionId: 'short' }),
      JSON.stringify({ deckId: 'deck', sessionId }),
      JSON.stringify({ deckId, sessionId, opponents: [] }),
    ]) {
      window.sessionStorage.setItem(playtestStorageKey, value)
      expect(readHandle()).toBeNull()
      expect(window.sessionStorage.getItem(playtestStorageKey)).toBeNull()
    }
  })
})

describe('playtest presentation', () => {
  it('maps each browser choice to its native control, and blocks a required input it cannot offer', () => {
    expect(choiceControl(inputs.payLife)).toBe('radio')
    expect(choiceControl(inputs.scryBottom)).toBe('radio')
    expect(choiceControl(inputs.targetPlayer)).toBe('radio')
    expect(choiceControl(inputs.targetObject)).toBe('select')
    expect(choiceControl(inputs.xValue)).toBe('number')
    expect(choiceControl(inputs.manaColor)).toBe('radio')
    expect(choiceControl(inputs.revealCard)).toBe('radio')
    expect(choiceControl(inputs.libraryCard)).toBe('radio')
    expect(choiceControl(inputs.attackers)).toBe('rows')
    expect(choiceControl(inputs.blockers)).toBe('rows')
    expect(choiceControl(inputs.bottomHand)).toBe('cards')
    expect(actionChoices(action({ id: 'bottom_hand', type: 'bottom_hand', inputs: [inputs.bottomHand] }))).toEqual({
      inputs: [inputs.bottomHand],
      blocked: false,
    })
    expect(choiceControl(inputs.unoffered)).toBe('none')
    expect(actionChoices(action({ id: 'activate:p1:battlefield:5:0', type: 'activate_ability', inputs: [inputs.unoffered] }))).toEqual({
      inputs: [],
      blocked: true,
    })
    expect(publishedNumbers(inputs.xValue)).toEqual([0, 1, 2])
  })

  it('offers a mana color as a required choice of the published colors, in words', () => {
    const tap = action({ id: 'activate_mana:p1:battlefield:0:0', type: 'activate_mana_ability', objectName: 'Command Tower', inputs: [inputs.manaColor] })
    expect(actionChoices(tap)).toEqual({ inputs: [inputs.manaColor], blocked: false })
    expect(actionLabel(tap, mainPhase())).toBe('Tap Command Tower for mana')
    expect(choiceLegend(inputs.manaColor)).toBe('Mana color')
    expect(inputs.manaColor.options.map((option) => optionLabel(inputs.manaColor, option))).toEqual(['Blue', 'Green'])
    expect(noChoiceLabel(inputs.manaColor)).toBeNull()
  })

  it('offers a land to reveal as an optional choice whose first answer reveals nothing', () => {
    const play = action({ id: 'play_land:p1:hand:2', type: 'play_land', objectName: 'Vineglimmer Snarl', inputs: [inputs.revealCard] })
    expect(actionChoices(play)).toEqual({ inputs: [inputs.revealCard], blocked: false })
    expect(choiceLegend(inputs.revealCard)).toBe('Card to reveal')
    expect(noChoiceLabel(inputs.revealCard)).toBe("Don't reveal")
    expect(inputs.revealCard.options.map((option) => optionLabel(inputs.revealCard, option))).toEqual(['Forest', 'Island'])
    for (const other of [inputs.payLife, inputs.scryBottom, inputs.targetPlayer, inputs.targetObject, inputs.xValue]) {
      expect(noChoiceLabel(other)).toBeNull()
    }
  })

  it('leaves out an optional input with no published option, but keeps a required one', () => {
    const emptyReveal = { ...inputs.revealCard, options: [] }
    const snarl = action({ id: 'play_land:p1:hand:2', type: 'play_land', objectName: 'Vineglimmer Snarl', inputs: [emptyReveal] })
    expect(actionChoices(snarl)).toEqual({ inputs: [], blocked: false })
    const noAttackers = action({ id: 'declare_attackers', type: 'declare_attackers', inputs: [{ ...inputs.attackers, options: [] }] })
    expect(actionChoices(noAttackers)).toEqual({ inputs: [], blocked: false })
    const emptyColor = { ...inputs.manaColor, options: [] }
    expect(actionChoices(action({ id: 'activate_mana:p1:battlefield:0:0', type: 'activate_mana_ability', inputs: [emptyColor] }))).toEqual({
      inputs: [emptyColor],
      blocked: false,
    })
  })

  it('offers a library search as an optional choice of distinct cards whose first answer finds nothing', () => {
    expect(choiceLegend(inputs.libraryCard)).toBe('Card to find')
    expect(noChoiceLabel(inputs.libraryCard)).toBe('Find nothing')
    expect(shownOptions(inputs.libraryCard).map((option) => option.id)).toEqual(['p1:library:3', 'p1:library:9'])
    expect(shownOptions(inputs.libraryCard).map((option) => optionLabel(inputs.libraryCard, option))).toEqual(['Forest', 'Island'])
    expect(shownOptions(inputs.revealCard)).toEqual(inputs.revealCard.options)
    expect(noChoiceLabel({ ...inputs.libraryCard, required: true })).toBeNull()
  })

  it('groups attack rows by attacker, numbering creatures that share a name, so each attacks at most one seat', () => {
    expect(choiceLegend(inputs.attackers)).toBe('Attackers')
    expect(combatRowGroups(inputs.attackers, combatSession())).toEqual([
      {
        creatureId: 'p1:battlefield:7',
        legend: 'Grizzly Bears (1)',
        noneLabel: "Don't attack",
        rows: [
          { optionId: 'p1:battlefield:7:attacks:p2', label: 'Seat 2 (p2)' },
          { optionId: 'p1:battlefield:7:attacks:p3', label: 'Seat 3 (p3)' },
        ],
      },
      {
        creatureId: 'p1:battlefield:8',
        legend: 'Grizzly Bears (2)',
        noneLabel: "Don't attack",
        rows: [
          { optionId: 'p1:battlefield:8:attacks:p2', label: 'Seat 2 (p2)' },
          { optionId: 'p1:battlefield:8:attacks:p3', label: 'Seat 3 (p3)' },
        ],
      },
    ])
  })

  it('groups block rows by blocker and names each attacker with its controller', () => {
    expect(choiceLegend(inputs.blockers)).toBe('Blockers')
    expect(combatRowGroups(inputs.blockers, combatSession())).toEqual([
      {
        creatureId: 'p1:battlefield:7',
        legend: 'Grizzly Bears',
        noneLabel: "Don't block",
        rows: [
          { optionId: 'p1:battlefield:7:blocks:p2:battlefield:0', label: 'Ember Imp, controlled by Seat 2 (p2)' },
          { optionId: 'p1:battlefield:7:blocks:p3:battlefield:0', label: 'Ember Imp, controlled by Seat 3 (p3)' },
        ],
      },
    ])
    // Without the table, an attacker is named by its identifier, and a value that is not a row is skipped.
    const odd = input({ key: 'blockers', choice: 'blockers', kind: 'blockers', options: [...inputs.blockers.options.slice(0, 1), { id: 'x', label: 'X', value: 'x' as never, details: {} }] })
    expect(combatRowGroups(odd).map((group) => group.rows.map((row) => row.label))).toEqual([['p2:battlefield:0']])
  })

  it('names actions, with an engine-bound target', () => {
    const labels = choiceSession().legalActions.map((candidate) => actionLabel(candidate, choiceSession()))
    expect(labels).toEqual([
      'Play Hallowed Fountain',
      'Activate Voltaic Key',
      'Cast Stroke of Genius',
      'Cast Lightning Bolt targeting Seat 2 (p2)',
      'Put cards from your hand on the bottom',
      'Activate Puzzle Box',
      'Pass priority',
    ])
  })

  it('offers the cards owed to the bottom as a checkbox group, and names the commander choices', () => {
    expect(choiceLegend(inputs.bottomHand)).toBe('Cards to put on the bottom')
    expect(inputs.bottomHand.options.map((option) => optionLabel(inputs.bottomHand, option))).toEqual(['Island', 'Forest', 'Plains'])
    expect(cardCountMessage(1)).toBe('Choose exactly 1 card.')
    expect(cardCountMessage(2)).toBe('Choose exactly 2 cards.')
    const table = mainPhase()
    const back = action({ id: 'choose_commander_zone:p1:battlefield:0:command', type: 'choose_commander_zone', objectName: 'Simic Envoy' })
    const leave = action({ id: 'choose_commander_zone:p1:battlefield:0:graveyard', type: 'choose_commander_zone', objectName: 'Simic Envoy' })
    expect(actionLabel(back, table)).toBe('Return Simic Envoy to the command zone')
    expect(actionLabel(leave, table)).toBe('Leave Simic Envoy in the graveyard')
  })

  it('names a bound target permanent with its controller', () => {
    const base = mainPhase()
    const ring = (id: string, controllerId: string) => ({
      card: card({ id, name: 'Sol Ring', controllerId, ownerId: controllerId, zone: 'battlefield' }),
      power: null,
      toughness: null,
      keywords: [],
      isModified: false,
    })
    const table = {
      ...base,
      players: base.players.map((player) =>
        player.playerId === 'p2' ? { ...player, battlefield: [ring('p2:battlefield:1', 'p2')] } : player.playerId === 'p1' ? { ...player, battlefield: [ring('p1:battlefield:5', 'p1')] } : player,
      ),
    }
    const bolt = action({ id: 'cast:p1:hand:2:target:p2:battlefield:1', type: 'cast_spell', objectName: 'Lightning Bolt' })
    expect(actionLabel(bolt, table)).toBe('Cast Lightning Bolt targeting Sol Ring, controlled by Seat 2 (p2)')
  })

  it('says each stop reason, and offers Continue only after budget_exhausted', () => {
    expect(stopReasonMessage('human_choice', 0)).toBe('Your action was applied. Your choice is next.')
    expect(stopReasonMessage('game_over', 4)).toBe('The game is over.')
    expect(stopReasonMessage('no_legal_actions', 1)).toBe('No seat has a legal action, so the game cannot continue.')
    expect(stopReasonMessage('budget_exhausted', 25)).toContain('Choose Continue')
    expect(stopReasonMessage('ai_failed', 2, 'illegal_target')).toContain('(Illegal target)')
    expect(canContinue(mainPhase({ stopReason: 'budget_exhausted' }))).toBe(true)
    for (const stopReason of ['human_choice', 'game_over', 'no_legal_actions', 'ai_failed', null]) {
      expect(canContinue(mainPhase({ stopReason }))).toBe(false)
    }
    expect(canContinue(mainPhase({ stopReason: 'budget_exhausted', status: 'finished' }))).toBe(false)
  })

  it('words rejected reasons and capacity waits', () => {
    expect(rejectedMessage('unexpected_action_args')).toBe('That action rejected an unexpected input.')
    expect(rejectedMessage('mana_color_choice_required')).toBe('Choose a mana color, then try again.')
    expect(rejectedMessage('invalid_mana_color')).toBe('That color is not available. Choose one of the listed colors.')
    expect(rejectedMessage('invalid_reveal_card_choice')).toBe('That card cannot be revealed. Choose another, or do not reveal.')
    expect(rejectedMessage('invalid_library_card_choice')).toBe('That card cannot be found by this search. Choose another, or find nothing.')
    expect(rejectedMessage('duplicate_attacker')).toBe('Each creature can attack only one player.')
    expect(rejectedMessage('multiple_blockers_unsupported')).toBe('Only one creature can block each attacker.')
    expect(rejectedMessage('invalid_bottom_count')).toBe('Choose exactly as many cards as you owe to the bottom.')
    expect(rejectedMessage('duplicate_bottom_cards')).toBe('Choose each card only once.')
    expect(rejectedMessage(null)).toBe('The rules rejected that action. Review the table and choose again.')
    expect(capacityMessage(null)).toContain('in a minute')
    expect(capacityMessage(60)).toContain('in a minute')
    expect(capacityMessage(300)).toContain('in 5 minutes')
  })

  it('reads a session opponents in seat order', () => {
    expect(sessionOpponents(mainPhase())).toEqual([...opponentIds])
  })
})
