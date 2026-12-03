import { describe, expect, it } from 'vitest'

import {
  coverageText,
  editionText,
  engineStatusExplanations,
  engineStatusLabels,
  engineStatusOrder,
  exampleText,
  rulesStateCopy,
} from './presentation'

describe('glossary presentation', () => {
  it('labels every engine status as text, with no_capability_needed as "No engine support needed"', () => {
    expect(engineStatusOrder).toEqual(['implemented', 'partial', 'no_capability_needed', 'not_implemented'])
    expect(engineStatusLabels.no_capability_needed).toBe('No engine support needed')
    for (const status of engineStatusOrder) {
      expect(engineStatusLabels[status]).not.toBe('')
      // One sentence each.
      expect(engineStatusExplanations[status].match(/\.(\s|$)/gu)).toHaveLength(1)
    }
    expect(engineStatusExplanations.no_capability_needed).toContain('does not mark any card as supported')
  })

  it('shows coverage as covered of total cards, or Coverage unknown', () => {
    expect(coverageText({ covered: 120, total: 2900 }, true)).toBe('120 of 2,900 cards')
    expect(coverageText({ covered: 0, total: 0 }, true)).toBe('0 of 0 cards')
    expect(coverageText(null, true)).toBe('Coverage unknown')
    expect(coverageText({ covered: 1, total: 2 }, false)).toBe('Coverage unknown')
  })

  it('names the edition and its effective date when known', () => {
    expect(editionText({ state: 'available', rules_version: 'e2e-1', effective_date: '2026-01-01', parser_version: 'structural-v2' })).toBe(
      'Rules edition e2e-1, effective 2026-01-01',
    )
    expect(editionText({ state: 'available', rules_version: 'e2e-1', effective_date: null, parser_version: null })).toBe('Rules edition e2e-1')
    expect(editionText({ state: 'no_ruleset', rules_version: null, effective_date: null, parser_version: null })).toBeNull()
  })

  it('removes only the leading Example: and the space after it', () => {
    expect(exampleText('Example: Placeholder example text.')).toBe('Placeholder example text.')
    expect(exampleText('Example:Placeholder.')).toBe('Placeholder.')
    expect(exampleText('Example:  Two spaces.')).toBe(' Two spaces.')
    expect(exampleText('Placeholder with Example: inside.')).toBe('Placeholder with Example: inside.')
    expect(exampleText('example: lower case stays.')).toBe('example: lower case stays.')
  })

  it('names the ingest command for no_ruleset and no_text, and migrate for unavailable', () => {
    expect(rulesStateCopy.no_ruleset.body).toContain('pnpm rules:ingest --file <name>')
    expect(rulesStateCopy.no_ruleset.body).toContain('hand-downloaded')
    expect(rulesStateCopy.no_text.body).toContain('pnpm rules:ingest --file <name>')
    expect(rulesStateCopy.unavailable.body).toContain('migrate')
    expect(rulesStateCopy.unavailable.body).not.toContain('rules:ingest')
  })
})
