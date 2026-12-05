import { describe, expect, it } from 'vitest'

import {
  allowedLiterals,
  componentStyles,
  declarations,
  declaredTokens,
  fontFaceFamilies,
  governedGroup,
  markedBlock,
  mediaPreludes,
  styleText,
  styles,
  systemFonts,
  type GovernedGroup,
} from './styleSources'

/**
 * The foundation tokens live in the block of styles.css marked `foundations`. These tests keep
 * literal values out of every governed property, hold width breakpoints to the breakpoint tokens,
 * and hold the font family tokens to fonts the reader has or the application loads. The allowed
 * tokens are read from the styles, so a new token needs no edit here.
 */

const paletteMarkers = ['palette: light', 'palette: dark (system)', 'palette: dark']
const foundations = declaredTokens(markedBlock('foundations'))
const definedTokens = new Set([...Object.keys(foundations), ...Object.keys(declaredTokens(markedBlock(paletteMarkers[0] ?? '')))])

/** styles.css without the bodies of the palette and foundations blocks, where literals belong. */
function outsideTokenBlocks(source: string): string {
  let rest = source
  for (const marker of [...paletteMarkers, 'foundations']) {
    const body = markedBlock(marker)
    if (!rest.includes(body)) {
      throw new Error(`The block marked ${marker} holds a comment; the check cannot remove it`)
    }
    rest = rest.replace(body, '')
  }
  return rest
}

type Piece =
  | { kind: 'word'; text: string }
  | { kind: 'operator'; text: string }
  | { kind: 'function'; name: string; inner: string }

/** Splits a value into words, operators, and function calls with their inner text. */
function pieces(text: string): Piece[] {
  const result: Piece[] = []
  let index = 0
  while (index < text.length) {
    const char = text[index] ?? ''
    if (/\s/u.test(char)) {
      index += 1
    } else if (char === ',' || char === '/' || char === '*') {
      result.push({ kind: 'operator', text: char })
      index += 1
    } else if (char === ')') {
      throw new Error(`Unmatched parenthesis in ${text}`)
    } else if (char === '"' || char === "'") {
      const end = text.indexOf(char, index + 1)
      if (end < 0) {
        throw new Error(`Unclosed string in ${text}`)
      }
      result.push({ kind: 'word', text: text.slice(index, end + 1) })
      index = end + 1
    } else {
      let end = index
      while (end < text.length && !/[\s,/*()"']/u.test(text[end] ?? '')) {
        end += 1
      }
      const word = text.slice(index, end)
      if (text[end] === '(') {
        let depth = 0
        let close = end
        for (; close < text.length; close += 1) {
          if (text[close] === '(') {
            depth += 1
          } else if (text[close] === ')') {
            depth -= 1
            if (depth === 0) {
              break
            }
          }
        }
        if (close >= text.length) {
          throw new Error(`Unclosed parenthesis in ${text}`)
        }
        result.push({ kind: 'function', name: word.toLowerCase(), inner: text.slice(end + 1, close) })
        index = close + 1
      } else {
        result.push(word === '+' || word === '-' ? { kind: 'operator', text: word } : { kind: 'word', text: word })
        index = end
      }
    }
  }
  return result
}

const mathFunctions = new Set(['calc', 'min', 'max', 'clamp'])
const percentage = /^-?(?:\d+|\d*\.\d+)%$/u
const unitless = /^-?(?:\d+|\d*\.\d+)$/u
const identifier = /^-?[a-z][a-z-]*$/u
/** Keywords a transition takes that are not property names: timing must come from a token. */
const transitionKeywords = new Set(['ease', 'ease-in', 'ease-out', 'ease-in-out', 'linear', 'step-start', 'step-end', 'normal', 'allow-discrete'])

interface Context {
  property: string
  group: GovernedGroup
  /** Every token a style source declares: the defined tokens and any local custom property. */
  declared: Set<string>
  defined: Set<string>
}

function wordAllowed(word: string, context: Context, math: boolean, before: Piece | undefined, after: Piece | undefined): boolean {
  const allowed = allowedLiterals[context.group]
  if (allowedLiterals['every governed property'].includes(word) || allowed.includes(word)) {
    return true
  }
  if (allowed.includes('<percentage>') && percentage.test(word)) {
    return true
  }
  if (context.property === 'transition' && !math && allowed.includes('<property-name>')) {
    return identifier.test(word) && !transitionKeywords.has(word)
  }
  const factor = (piece: Piece | undefined, operators: string[]): boolean =>
    piece?.kind === 'operator' && operators.includes(piece.text)
  return math && unitless.test(word) && (factor(before, ['*', '/']) || factor(after, ['*']))
}

function pieceProblems(list: Piece[], context: Context, math: boolean): string[] {
  return list.flatMap((piece, index): string[] => {
    if (piece.kind === 'operator') {
      return math || piece.text === ',' || piece.text === '/' ? [] : [`operator ${piece.text} outside a math function`]
    }
    if (piece.kind === 'word') {
      return wordAllowed(piece.text, context, math, list[index - 1], list[index + 1]) ? [] : [`literal ${piece.text}`]
    }
    if (piece.name === 'var') {
      const comma = piece.inner.indexOf(',')
      const name = (comma < 0 ? piece.inner : piece.inner.slice(0, comma)).trim()
      if (!/^--[a-z0-9-]+$/u.test(name)) {
        return [`unreadable reference var(${piece.inner})`]
      }
      const token = name.slice(2)
      if (comma < 0) {
        return context.defined.has(token) ? [] : [`${name} is not a palette or foundation token`]
      }
      const fallback = pieces(piece.inner.slice(comma + 1))
      return [
        ...(context.declared.has(token) ? [`${name} is declared, so it takes no fallback`] : []),
        ...(fallback.length === 0 ? [`empty fallback for ${name}`] : pieceProblems(fallback, context, math)),
      ]
    }
    if (mathFunctions.has(piece.name) || (piece.name === '' && math)) {
      return pieceProblems(pieces(piece.inner), context, true)
    }
    return [`function ${piece.name}()`]
  })
}

function valueProblems(property: string, group: GovernedGroup, rawValue: string, declared: Set<string>, defined: Set<string>): string[] {
  const value = rawValue.replace(/\s*!important$/iu, '')
  if (property === 'font') {
    return value === 'inherit' ? [] : ['the only font shorthand allowed is inherit']
  }
  if (property === 'font-family') {
    const token = /^var\(--(font-[a-z0-9-]+)\)$/u.exec(value)?.[1]
    return value === 'inherit' || (token !== undefined && defined.has(token)) ? [] : ['a font family is a --font- token or inherit']
  }
  return pieceProblems(pieces(value), { property, group, declared, defined }, false)
}

/** Every governed-property problem in a style sheet, one line each. */
function literalProblems(css: string, defined: Set<string> = definedTokens): string[] {
  const all = declarations(css)
  const local = all.filter(({ property }) => property.startsWith('--')).map(({ property }) => property)
  const declared = new Set([...defined, ...local.map((property) => property.slice(2))])
  return [
    ...[...new Set(local)].map((property) => `${property} is declared outside the palette and foundations blocks`),
    ...all.flatMap(({ property, value }) => {
      const group = governedGroup(property)
      return group === null
        ? []
        : valueProblems(property, group, value, declared, defined).map((problem) => `${property}: ${value} (${problem})`)
    }),
  ]
}

/** Every width condition that is not range syntax against a breakpoint value. */
function breakpointProblems(css: string, breakpoints: Set<string>): string[] {
  return mediaPreludes(css).flatMap((prelude) =>
    [...prelude.matchAll(/\(([^()]*)\)/gu)]
      .map((match) => (match[1] ?? '').trim())
      .filter((condition) => /width|inline-size/iu.test(condition))
      .filter((condition) => {
        const value = /^width (?:>=|<=|<) (\S+)$/u.exec(condition)?.[1]
        return value === undefined || !breakpoints.has(value)
      })
      .map((condition) => `@media ${prelude}: (${condition}) is not range syntax against a breakpoint token`),
  )
}

const genericFamilies = new Set([
  'serif',
  'sans-serif',
  'monospace',
  'cursive',
  'fantasy',
  'system-ui',
  'ui-serif',
  'ui-sans-serif',
  'ui-monospace',
  'ui-rounded',
  'math',
  'emoji',
  'fangsong',
])

/** The families a font family value names that are not generic, system, or loaded. */
function unknownFamilies(value: string, loaded: string[]): string[] {
  return value
    .split(',')
    .map((family) => family.trim().replace(/^(["'])(.*)\1$/u, '$2'))
    .filter((family) => !genericFamilies.has(family) && !systemFonts.includes(family) && !loaded.includes(family))
}

/**
 * Temporary: the feature directories whose components still hold literals. Each conversion batch
 * shows a green run for its own directories with FOUNDATIONS_SCOPE; the list and the variable are
 * deleted when the last batch lands.
 */
const pending = ['accounts', 'admin', 'analytics', 'catalog', 'collection', 'decks', 'glossary', 'home', 'playtest'].map(
  (feature) => `/src/features/${feature}`,
)

const sources: [path: string, css: string][] = [['/src/app/styles.css', outsideTokenBlocks(styles)], ...componentStyles]

function under(directory: string): (source: [string, string]) => boolean {
  return ([path]) => path.startsWith(`${directory}/`)
}

/**
 * The sources a run checks. Without a scope: everything outside the pending directories. With
 * one (comma-separated directories, relative to the repository or the frontend root): exactly the
 * sources under those directories, pending or not.
 */
function checkedSources(scope: string | undefined): [path: string, css: string][] {
  if (scope === undefined || scope.trim() === '') {
    return sources.filter((source) => !pending.some((directory) => under(directory)(source)))
  }
  const directories = scope.split(',').map(
    (entry) =>
      `/${entry
        .trim()
        .replace(/^\.?\//u, '')
        .replace(/^src\/frontend\//u, '')
        .replace(/\/+$/u, '')}`,
  )
  for (const directory of directories) {
    if (!sources.some(under(directory))) {
      throw new Error(`FOUNDATIONS_SCOPE names ${directory}, which holds no style source`)
    }
  }
  return sources.filter((source) => directories.some((directory) => under(directory)(source)))
}

const checked = checkedSources(process.env['FOUNDATIONS_SCOPE'])
const breakpoints = new Set(
  Object.entries(foundations)
    .filter(([name]) => name.startsWith('breakpoint-'))
    .map(([, value]) => value),
)

describe('the checked style sources', () => {
  it('include styles.css and the components outside the pending directories', () => {
    const paths = checkedSources(undefined).map(([path]) => path)
    expect(paths).toContain('/src/app/styles.css')
    expect(paths).toContain('/src/app/ThemeControl.vue')
    expect(paths).toContain('/src/shared/cards/SetBadge.vue')
    expect(paths.filter((path) => path.startsWith('/src/features/'))).toEqual([])
  })

  it('lists only pending directories that hold components', () => {
    for (const directory of pending) {
      expect(sources.some(under(directory)), directory).toBe(true)
    }
  })

  it('are exactly the named directories when a scope is set, pending or not', () => {
    const paths = checkedSources('src/features/home, src/frontend/src/shared/').map(([path]) => path)
    expect(paths.length).toBeGreaterThan(0)
    expect(paths.every((path) => path.startsWith('/src/features/home/') || path.startsWith('/src/shared/'))).toBe(true)
    expect(paths.some((path) => path.startsWith('/src/features/home/'))).toBe(true)
    expect(paths).toContain('/src/shared/cards/SetBadge.vue')
    expect(paths).not.toContain('/src/app/styles.css')
  })

  it('fail on a scope that names no style source', () => {
    expect(() => checkedSources('src/features/nowhere')).toThrow()
  })
})

describe('governed style values', () => {
  it.each(checked)('come from tokens or the allowed literals in %s', (_path, css) => {
    expect(literalProblems(css)).toEqual([])
  })
})

describe('width breakpoints', () => {
  it('are five tokens in rem', () => {
    expect(breakpoints.size).toBe(5)
    for (const value of breakpoints) {
      expect(value).toMatch(/^\d+(?:\.\d+)?rem$/u)
    }
  })

  it.each(checked)('are range syntax against a breakpoint token in %s', (_path, css) => {
    expect(breakpointProblems(css, breakpoints)).toEqual([])
  })
})

describe('font family tokens', () => {
  const loaded = sources.flatMap(([, css]) => fontFaceFamilies(css))
  const families = Object.entries(foundations).filter(([name]) => name.startsWith('font-'))

  it('exist', () => {
    expect(families.map(([name]) => name).sort()).toEqual(['font-mono', 'font-sans', 'font-serif'])
  })

  it.each(families)('--%s names only generic, system, or loaded fonts', (_name, value) => {
    expect(unknownFamilies(value, loaded)).toEqual([])
  })
})

/** The checks' own cases, against a fixed token set so they do not move with the styles. */
describe('the literal check', () => {
  const defined = new Set([
    'accent',
    'border',
    'focus',
    'shadow',
    'content-width',
    'header-height',
    'space-sm',
    'space-lg',
    'type-sm',
    'weight-strong',
    'leading-body',
    'font-sans',
    'radius-sm',
    'elevation-popover',
    'layer-header',
    'duration-fast',
    'ease-standard',
    'focus-width',
    'focus-offset',
    'stripe-width',
  ])
  const problems = (css: string): string[] => literalProblems(css, defined)

  it.each([
    ['a token', 'a { gap: var(--space-sm); }'],
    ['zero and the global keywords', 'a { margin: 0; padding: inherit; gap: initial; z-index: unset; font-size: revert; }'],
    ['a multi-value shorthand of tokens', 'a { padding: var(--space-sm) var(--space-lg) 0; }'],
    ['the page inline padding', 'a { padding-inline: max(var(--space-lg), (100% - var(--content-width)) / 2); }'],
    ['a multiplied token', 'a { margin-top: calc(var(--space-lg) * 2); gap: calc(-1 * var(--space-sm)); padding: calc(var(--space-lg) / 2); }'],
    ['a token sum', 'a { scroll-padding-top: calc(var(--header-height) + var(--space-lg)); }'],
    ['a fallback of a token on an undeclared property', 'a { scroll-padding-top: calc(var(--header-block-size, var(--header-height)) + var(--space-lg)); }'],
    ['auto margins', 'a { margin: 0 auto; margin-inline-end: auto; }'],
    ['hairlines in borders, outlines, gaps, and margins', 'a { border: 1px solid var(--border); border-bottom: 2px dashed currentColor; outline: 2px dotted var(--focus); outline-offset: -1px; gap: 1px; margin: -1px; }'],
    ['a token border width', 'a { border-left: var(--stripe-width) solid var(--accent); border-width: var(--stripe-width); }'],
    ['off values', 'a { box-shadow: none; transition: none; animation: none; outline: none; border: none; border-top: 0; }'],
    ['normal', 'a { line-height: normal; letter-spacing: normal; gap: normal; }'],
    ['percentages in spacing and radius', 'a { padding: 5%; margin-left: 50%; gap: 2%; border-radius: 50%; }'],
    ['a transition of named properties', 'a { transition: transform var(--duration-fast) var(--ease-standard), border-color var(--duration-fast) var(--ease-standard); }'],
    ['transition parts', 'a { transition-duration: var(--duration-fast); transition-timing-function: var(--ease-standard); }'],
    ['the focus ring', 'a { outline: var(--focus-width) solid var(--focus); outline-offset: var(--focus-offset); }'],
    ['font: inherit and a font family token', 'a { font: inherit; font-family: var(--font-sans); } b { font-family: inherit; }'],
    ['type tokens', 'a { font-size: var(--type-sm); font-weight: var(--weight-strong); line-height: var(--leading-body); }'],
    ['shadow, radius, and layer tokens', 'a { box-shadow: var(--elevation-popover); border-radius: var(--radius-sm) 0; z-index: var(--layer-header); }'],
    ['an important token', 'a { margin: var(--space-sm) !important; }'],
    ['free properties', 'a { width: 12rem; min-height: 2.5rem; inset: 0.5rem; top: 1rem; grid-template-columns: 1fr 20rem; flex: 1 1 14rem; opacity: 0.75; border-color: var(--accent); border-style: dashed; transform: translateY(-200%); }'],
  ])('accepts %s', (_name, css) => {
    expect(problems(css)).toEqual([])
  })

  it.each([
    ['a literal font size', 'a { font-size: 0.9rem; }'],
    ['a literal weight', 'a { font-weight: 700; }'],
    ['a weight keyword', 'a { font-weight: bold; }'],
    ['a size keyword', 'a { font-size: small; }'],
    ['a border width keyword', 'a { border: thick solid var(--border); }'],
    ['a literal line height', 'a { line-height: 1.5; }'],
    ['literal tracking', 'a { letter-spacing: 0.08em; }'],
    ['a literal gap', 'a { gap: 0.75rem; }'],
    ['a zero with a unit', 'a { margin: 0px; }'],
    ['a literal in a multi-value padding', 'a { padding: var(--space-sm) 0.8rem; }'],
    ['a literal in a side padding', 'a { padding-inline-start: 1rem; }'],
    ['a literal in scroll padding', 'a { scroll-padding-top: 1rem; }'],
    ['a hairline in padding', 'a { padding: 1px; }'],
    ['a length that is no hairline in a border', 'a { border: 3px solid var(--border); }'],
    ['a literal stripe in a border shorthand', 'a { border-left: 0.3rem solid var(--accent); }'],
    ['a literal in a border width', 'a { border-bottom-width: 0.2rem; }'],
    ['a literal in an outline shorthand', 'a { outline: 0.2rem solid var(--focus); }'],
    ['a literal outline offset', 'a { outline-offset: 0.2rem; }'],
    ['a literal radius', 'a { border-radius: 0.45rem; }'],
    ['a literal corner radius', 'a { border-top-left-radius: 999px; }'],
    ['a percentage font size', 'a { font-size: 90%; }'],
    ['a literal shadow', 'a { box-shadow: 0 1.25rem 3.5rem var(--shadow); }'],
    ['a literal layer', 'a { z-index: 5; }'],
    ['a negative layer', 'a { z-index: -1; }'],
    ['a literal duration in a transition shorthand', 'a { transition: transform 120ms var(--ease-standard); }'],
    ['a timing keyword in a transition shorthand', 'a { transition: transform var(--duration-fast) ease-out; }'],
    ['a timing function in a transition shorthand', 'a { transition: transform var(--duration-fast) cubic-bezier(0.2, 0, 0, 1); }'],
    ['a timing keyword on its own', 'a { transition-timing-function: ease; }'],
    ['a literal duration on its own', 'a { transition-duration: 0.2s; }'],
    ['a literal animation', 'a { animation: spin 1s linear infinite; }'],
    ['a literal animation duration', 'a { animation-duration: 300ms; }'],
    ['a font shorthand', 'a { font: 700 1rem/1.5 Georgia, serif; }'],
    ['a font shorthand of tokens', 'a { font: var(--weight-strong) var(--type-sm) var(--font-sans); }'],
    ['a font family name', 'a { font-family: Inter, sans-serif; }'],
    ['a quoted font family', 'a { font-family: "Helvetica Neue"; }'],
    ['a generic font family', 'a { font-family: monospace; }'],
    ['a font family from a token that is no font token', 'a { font-family: var(--space-sm); }'],
    ['a font family token with a literal after it', 'a { font-family: var(--font-sans), Arial; }'],
    ['a literal in a math function', 'a { padding-inline: max(1rem, (100% - var(--content-width)) / 2); }'],
    ['a literal in a nested math function', 'a { margin: calc(var(--space-lg) + min(var(--space-sm), 0.5rem)); }'],
    ['a literal inside parentheses in a math function', 'a { margin: calc((var(--space-lg) + 1rem) * 2); }'],
    ['a unitless number that is no factor', 'a { margin: calc(var(--space-lg) + 2); }'],
    ['a unitless number outside a math function', 'a { line-height: 2 * var(--leading-body); }'],
    ['a function that is not math', 'a { margin: env(safe-area-inset-top); }'],
    ['a literal token fallback', 'a { scroll-padding-top: var(--header-block-size, 5rem); }'],
    ['a literal in a nested token fallback', 'a { margin: var(--one, var(--two, 1rem)); }'],
    ['a fallback on a defined token', 'a { gap: var(--space-sm, var(--space-lg)); }'],
    ['an undefined token without a fallback', 'a { gap: var(--space-huge); }'],
    ['a local custom property read by a governed value', 'a { --gap: 1rem; gap: var(--gap); }'],
    ['a local custom property with a fallback', 'a { --gap: 1rem; } b { gap: var(--gap, var(--space-sm)); }'],
    ['a local custom property nothing governed reads', 'a { --indent: 2; width: calc(var(--indent) * 1rem); }'],
    ['a local custom property that copies a token', 'a { --local: var(--space-sm); }'],
    ['a literal inside a media block', '@media (width >= 48rem) { a { gap: 1rem; } }'],
    ['a literal inside a nested rule', 'a { &:hover { padding: 0.5rem; } }'],
    ['a literal behind a comment', 'a { /* gap: var(--space-sm); */ gap: 1rem; }'],
    ['an important literal', 'a { margin: 1rem !important; }'],
    ['a literal after a slash', 'a { border-radius: 50% / 0.5rem; }'],
  ])('rejects %s', (_name, css) => {
    expect(problems(css)).not.toEqual([])
  })

  it('rejects a literal in the second style block of a component', () => {
    const component = '<template><p>x</p></template>\n<style scoped>\n.a { gap: var(--space-sm); }\n</style>\n<style>\n.b { gap: 1rem; }\n</style>'
    expect(problems(styleText(component))).toEqual(['gap: 1rem (literal 1rem)'])
  })

  it('names the property, the value, and the reason', () => {
    expect(problems('a { padding: var(--space-sm) 0.8rem; --x: 0; }')).toEqual([
      '--x is declared outside the palette and foundations blocks',
      'padding: var(--space-sm) 0.8rem (literal 0.8rem)',
    ])
  })

  it('fails on a value it cannot read', () => {
    expect(() => problems('a { margin: "open; }')).toThrow()
  })
})

describe('the breakpoint check', () => {
  const values = new Set(['34rem', '48rem', '60rem'])

  it.each([
    ['at least', '@media (width >= 48rem) { a { gap: 0; } }'],
    ['below', '@media (width < 48rem) { a { gap: 0; } }'],
    ['at most', '@media (width <= 34rem) { a { gap: 0; } }'],
    ['a range of two conditions', '@media (width >= 48rem) and (width < 60rem) { a { gap: 0; } }'],
    ['conditions that are not width', '@media (prefers-color-scheme: dark) { a { gap: 0; } } @media (prefers-reduced-motion: no-preference) { a { gap: 0; } }'],
  ])('accepts %s', (_name, css) => {
    expect(breakpointProblems(css, values)).toEqual([])
  })

  it.each([
    ['min-width', '@media (min-width: 48rem) { a { gap: 0; } }'],
    ['max-width', '@media (max-width: 34rem) { a { gap: 0; } }'],
    ['pixels', '@media (width >= 768px) { a { gap: 0; } }'],
    ['an offset value', '@media (width <= 59.99rem) { a { gap: 0; } }'],
    ['a value no token names', '@media (width >= 50rem) { a { gap: 0; } }'],
    ['a reversed range', '@media (48rem <= width) { a { gap: 0; } }'],
    ['a strict lower bound', '@media (width > 48rem) { a { gap: 0; } }'],
    ['one bad condition of two', '@media (width >= 48rem) and (max-width: 59.99rem) { a { gap: 0; } }'],
    ['a bad condition in a nested media block', '@media (prefers-reduced-motion: no-preference) { @media (min-width: 48rem) { a { gap: 0; } } }'],
    ['a bad condition after a media type', '@media screen and (max-width: 767px) { a { gap: 0; } }'],
  ])('rejects %s', (_name, css) => {
    expect(breakpointProblems(css, values)).not.toEqual([])
  })
})

describe('the font family check', () => {
  it('accepts generic, system, and loaded fonts', () => {
    expect(unknownFamilies('ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif', [])).toEqual([])
    expect(unknownFamilies('"Loaded Face", Georgia, serif', fontFaceFamilies('@font-face { font-family: "Loaded Face"; }'))).toEqual([])
  })

  it('rejects a font nothing loads', () => {
    expect(unknownFamilies('Inter, ui-sans-serif, sans-serif', [])).toEqual(['Inter'])
    expect(unknownFamilies('"Helvetica Neue", Arial', ['Loaded Face'])).toEqual(['Helvetica Neue', 'Arial'])
  })
})
