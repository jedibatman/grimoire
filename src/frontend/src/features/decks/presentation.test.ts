import { describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import {
  canonicalWorkspaceQuery,
  canvasCards,
  canvasGroups,
  deckCopies,
  formatLabel,
  manaTokens,
  money,
  mutationSummaryText,
  normalizeDeckId,
  playtestPath,
  plural,
  resolvesToRegisteredRoute,
  rowStatusLabel,
  rowWarningLabel,
  workspaceQueryFor,
  workspaceViewState,
} from './presentation'
import { atraxaDeckId, card, entry, oracle, populatedWorkspace, workspace } from './testing/fixtures'

const Empty = { render: () => null }

describe('workspace view state', () => {
  it('reads valid values and applies the defaults otherwise', () => {
    expect(workspaceViewState({})).toEqual({ view: 'stacks', group: 'role' })
    expect(workspaceViewState({ view: 'grid', group: 'mana_value' })).toEqual({ view: 'grid', group: 'mana_value' })
    expect(workspaceViewState({ view: 'tiles', group: 'rarity' })).toEqual({ view: 'stacks', group: 'role' })
    expect(workspaceViewState({ view: ['list', 'grid'] })).toEqual({ view: 'list', group: 'role' })
  })

  it('drops only the invalid members and keeps everything else', () => {
    expect(canonicalWorkspaceQuery({})).toBeNull()
    expect(canonicalWorkspaceQuery({ view: 'list', group: 'type', other: 'kept' })).toBeNull()
    expect(canonicalWorkspaceQuery({ view: 'tiles', group: 'type', other: 'kept' })).toEqual({ group: 'type', other: 'kept' })
    expect(canonicalWorkspaceQuery({ view: 'grid', group: 'rarity' })).toEqual({ view: 'grid' })
    expect(canonicalWorkspaceQuery({ view: ['grid', 'list'] })).toEqual({})
    expect(canonicalWorkspaceQuery({ group: null })).toEqual({})
  })

  it('writes a chosen value and leaves a chosen default out of the URL', () => {
    expect(workspaceQueryFor({}, 'grid', 'role')).toEqual({ view: 'grid' })
    expect(workspaceQueryFor({ view: 'grid', other: 'kept' }, 'stacks', 'section')).toEqual({ other: 'kept', group: 'section' })
    expect(workspaceQueryFor({ view: 'grid', group: 'type' }, 'stacks', 'role')).toEqual({})
  })
})

describe('playtest route resolution', () => {
  function router(withPlaytest: boolean) {
    return createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/decks/:id', name: 'deck', component: Empty },
        ...(withPlaytest ? [{ path: '/decks/:id/playtest', name: 'deck-playtest', component: Empty }] : []),
        { path: '/:pathMatch(.*)*', name: 'not-found', component: Empty },
      ],
    })
  }

  it('finds a registered playtest route and refuses the catch-all', () => {
    const path = playtestPath(atraxaDeckId)
    expect(path).toBe(`/decks/${atraxaDeckId}/playtest`)
    expect(resolvesToRegisteredRoute(router(true), path)).toBe(true)
    expect(resolvesToRegisteredRoute(router(false), path)).toBe(false)
  })

  it('refuses an unnamed catch-all and a path with no match', () => {
    const unnamed = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/:rest(.*)', component: Empty }],
    })
    expect(resolvesToRegisteredRoute(unnamed, '/decks/x/playtest')).toBe(false)
    const bare = createRouter({ history: createMemoryHistory(), routes: [{ path: '/', component: Empty }] })
    expect(resolvesToRegisteredRoute(bare, '/decks/x/playtest')).toBe(false)
  })
})

describe('canvas grouping', () => {
  const cards = canvasCards(populatedWorkspace())

  it('groups by role from the type line and mana value, Land and Other last', () => {
    const groups = canvasGroups(cards, 'role', [])
    expect(groups.map((group) => [group.label, group.cards.map((item) => item.name), group.copies])).toEqual([
      ['Finisher', ['Craterhoof Behemoth'], 1],
      ['Creature', ['Llanowar Elves'], 2],
      ['Artifact', ['Sol Ring'], 1],
      ['Land', ['Forest'], 30],
    ])
  })

  it('puts a commander-designated card in the Commander group first', () => {
    const groups = canvasGroups(cards, 'role', [oracle.solRing])
    expect(groups[0]).toMatchObject({ id: 'role-commander', label: 'Commander' })
  })

  it('places an unmatched type in Other', () => {
    const odd = canvasCards(
      workspace({ entries: [entry({ id: 'e1', card: card({ name: 'Plane', typeLine: 'Plane — Dominaria' }) })], report: null }),
    )
    expect(canvasGroups(odd, 'role').map((group) => group.label)).toEqual(['Other'])
    expect(canvasGroups(odd, 'type').map((group) => group.label)).toEqual(['Other'])
  })

  it('groups by type, section, mana value, and color identity', () => {
    expect(canvasGroups(cards, 'type').map((group) => group.label)).toEqual(['Creature', 'Artifact', 'Land'])
    expect(canvasGroups(cards, 'section').map((group) => group.label)).toEqual(['Mainboard', 'Sideboard'])
    expect(canvasGroups(cards, 'mana_value').map((group) => group.label)).toEqual([
      'Mana value 0',
      'Mana value 1',
      'Mana value 6+',
    ])
    expect(canvasGroups(cards, 'color_identity').map((group) => group.label)).toEqual(['Colorless', 'G'])
  })

  it('reads mana value and colors from the card when no report row exists', () => {
    const unreported = canvasCards(
      workspace({
        entries: [
          entry({ id: 'e1', card: card({ name: 'Wastes', typeLine: 'Basic Land', manaValue: 0, colorIdentity: [] }) }),
          entry({ id: 'e2', card: card({ name: 'Mystery', manaValue: null, colorIdentity: null }) }),
          entry({ id: 'e3', card: card({ name: 'Golos', manaValue: 7.5, colorIdentity: ['G', 'W'] }) }),
        ],
        report: null,
      }),
    )
    expect(canvasGroups(unreported, 'color_identity').map((group) => group.label)).toEqual([
      'Colorless',
      'W/G',
      'Color unavailable',
    ])
    expect(canvasGroups(unreported, 'mana_value').map((group) => group.label)).toEqual([
      'Mana value 0',
      'Mana value 6+',
      'Mana value unavailable',
    ])
  })

  it('counts every entry copy and one copy per commander', () => {
    expect(deckCopies(populatedWorkspace())).toBe(35)
  })
})

describe('presentation helpers', () => {
  it('spells mana symbols out', () => {
    expect(manaTokens('{2}{G}{U/P}').map((token) => token.english)).toEqual([
      '2 generic mana',
      'one green mana',
      // An unrecognized symbol has no spoken form; the symbol component reads its text instead.
      null,
    ])
    expect(manaTokens(null)).toEqual([])
  })

  it('summarizes an import mutation', () => {
    expect(
      mutationSummaryText({
        entriesToInsert: 2,
        entriesToUpdate: 1,
        entriesToDelete: 0,
        commandersToInsert: 1,
        commandersToDelete: 0,
        touchedSections: ['mainboard'],
      }),
    ).toBe('2 entries added, 1 entry updated, 1 commander added')
    expect(
      mutationSummaryText({
        entriesToInsert: 0,
        entriesToUpdate: 0,
        entriesToDelete: 3,
        commandersToInsert: 0,
        commandersToDelete: 2,
        touchedSections: [],
      }),
    ).toBe('3 entries removed, 2 commanders removed')
    expect(
      mutationSummaryText({
        entriesToInsert: 0,
        entriesToUpdate: 0,
        entriesToDelete: 0,
        commandersToInsert: 0,
        commandersToDelete: 0,
        touchedSections: [],
      }),
    ).toBe('No changes to the deck')
  })

  it('labels formats, money, plurals, row status, and deck ids', () => {
    expect(formatLabel('commander')).toBe('Commander')
    expect(money('1.5')).toBe('$1.50')
    expect(money(null)).toBeNull()
    expect(plural(1, 'copy', 'copies')).toBe('1 copy')
    expect(plural(2, 'deck')).toBe('2 decks')
    expect(rowStatusLabel('resolved', 'Sol Ring')).toBe('Matched Sol Ring')
    expect(rowStatusLabel('ambiguous', null)).toBe('More than one card matches')
    expect(rowStatusLabel('unresolved', null)).toBe('No card matched')
    expect(rowWarningLabel('set_without_collector')).toBe('Set code ignored without a collector number.')
    expect(rowWarningLabel('companion_as_sideboard')).toBe('Companion imported as sideboard.')
    expect(normalizeDeckId(atraxaDeckId.toUpperCase())).toBe(atraxaDeckId)
    expect(normalizeDeckId('not-a-deck')).toBeNull()
    expect(normalizeDeckId(['x'])).toBeNull()
  })
})
