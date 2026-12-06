/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

import { describe, expect, it } from 'vitest'

import { allowedLiterals, declaredTokens, markedBlock, systemFonts } from './styleSources'

/**
 * The design system guide repeats the foundation tokens, the allowed literals, and the system
 * fonts so a reader finds them in one place. These tests hold each table to its source: the
 * foundations block of styles.css, and the constants the foundations check reads. The guide lives
 * outside the frontend root, so it is read from disk rather than imported.
 */

const guidePath = 'docs/design/design-system.md'
const guide = readFileSync(resolve(import.meta.dirname, '../../../..', guidePath), 'utf8')

/** The lines under a heading, up to the next heading of the same or a higher level. */
function section(heading: string): string[] {
  const lines = guide.split('\n')
  const start = lines.findIndex((line) => /^#{2,3} /u.test(line) && line.replace(/^#+ /u, '') === heading)
  if (start < 0) {
    throw new Error(`${guidePath} has no "${heading}" section`)
  }
  const level = (lines[start] ?? '').indexOf(' ')
  const rest = lines.slice(start + 1)
  const end = rest.findIndex((line) => /^#+ /u.test(line) && line.indexOf(' ') <= level)
  return end < 0 ? rest : rest.slice(0, end)
}

/** The cells of each table body row in a section: header and divider rows are left out. */
function tableRows(heading: string): string[][] {
  const rows = section(heading)
    .filter((line) => line.startsWith('|'))
    .map((line) => {
      if (!line.endsWith('|')) {
        throw new Error(`A table row in "${heading}" does not end with a pipe: ${line}`)
      }
      return line
        .slice(1, -1)
        .split(' | ')
        .map((cell) => cell.trim())
    })
  return rows.filter((cells, index) => {
    const divider = cells.every((cell) => /^:?-+:?$/u.test(cell))
    const header = rows[index + 1]?.every((cell) => /^:?-+:?$/u.test(cell)) ?? false
    return !divider && !header
  })
}

/** The text of every code span in a cell. */
function codeSpans(cell: string): string[] {
  return [...cell.matchAll(/`([^`]+)`/gu)].map((match) => match[1] ?? '')
}

const tokenRow = /^\| `--([a-z0-9-]+)` \| `([^`]+)` \| \S.* \|$/u

describe('the Foundations section of the design system guide', () => {
  const declared = declaredTokens(markedBlock('foundations'))
  // A loose match, so a token row with stray spacing or a missing backtick is collected and fails.
  // The character after the two hyphens keeps divider rows out.
  const tableLines = section('Foundations').filter((line) => /^\|\s*`?--[^-\s|]/u.test(line))
  const documented = new Map<string, string[]>()
  for (const line of tableLines) {
    const match = tokenRow.exec(line)
    if (match?.[1] !== undefined && match[2] !== undefined) {
      documented.set(match[1], [...(documented.get(match[1]) ?? []), match[2]])
    }
  }

  it('writes every token row as a token, a value, and a role', () => {
    const malformed = tableLines.filter((line) => !tokenRow.test(line))
    expect(malformed, `rows not in the form | \`--token\` | \`value\` | role |`).toEqual([])
  })

  it('finds the foundation tokens in the styles', () => {
    expect(Object.keys(declared).length).toBeGreaterThan(0)
  })

  it.each(Object.entries(declared))('lists --%s once with the value the styles define', (name, value) => {
    const values = documented.get(name)
    expect(values, `--${name} is in the foundations block but not in ${guidePath}`).toBeDefined()
    expect(values, `--${name} has more than one row in ${guidePath}`).toHaveLength(1)
    expect(values?.[0], `--${name} has a different value in ${guidePath}`).toBe(value)
  })

  it('lists the tokens in the order the styles define them', () => {
    expect([...documented.keys()], `token rows in ${guidePath}, in the order of the foundations block`).toEqual(
      Object.keys(declared),
    )
  })

  it('lists no token the styles do not define', () => {
    const unknown = [...documented.keys()].filter((name) => !(name in declared)).map((name) => `--${name}`)
    expect(unknown, `tokens in ${guidePath} that the foundations block does not define`).toEqual([])
  })
})

/** A cell that holds code spans and nothing else but the commas or spaces between them. */
const literalList = /^`[^`]+`(?:[\s,]+`[^`]+`)*$/u

describe('the Allowed Literals table of the design system guide', () => {
  it('repeats the allowed literals of every group of governed properties', () => {
    const documented = tableRows('Allowed Literals').map((cells): [string, string[]] => {
      const [group = '', literals = ''] = cells
      if (literals !== 'None' && !literalList.test(literals)) {
        throw new Error(`The ${group} row must hold only code spans, or None for an empty list: ${literals}`)
      }
      return [group.replaceAll('`', '').toLowerCase(), codeSpans(literals)]
    })
    expect(
      documented.map(([group]) => group),
      'one row per group, in the order of allowedLiterals',
    ).toEqual(Object.keys(allowedLiterals))
    for (const [group, literals] of documented) {
      expect(literals, `the allowed literals of ${group}`).toEqual(allowedLiterals[group as keyof typeof allowedLiterals])
    }
  })
})

describe('the System Fonts table of the design system guide', () => {
  it('repeats the system fonts', () => {
    const documented = tableRows('System Fonts').map((cells) => codeSpans(cells[0] ?? '').join(' '))
    expect(documented, 'one row per system font, in the order of systemFonts').toEqual([...systemFonts])
  })
})

describe('the Navigation section of the design system guide', () => {
  it('describes the primary links, the account menu, and the bottom bar', () => {
    const text = section('Navigation').join('\n')
    for (const subject of ['**Primary links.**', '**Account menu.**', '**Bottom bar.**', '`--bottom-bar-block-size`']) {
      expect(text, subject).toContain(subject)
    }
  })
})

