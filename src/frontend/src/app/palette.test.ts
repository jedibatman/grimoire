import { describe, expect, it } from 'vitest'

import shellHtml from '../../index.html?raw'

import { declaredTokens, markedBlock } from './styleSources'
import styles from './styles.css?raw'
import themeControl from './ThemeControl.vue?raw'

/**
 * The palette lives in three marked blocks of styles.css: light (the default), dark for a dark
 * operating system without a light override, and dark for an explicit dark choice. These tests
 * hold the blocks to WCAG AA contrast and keep literal colors out of every other style.
 */

type Palette = Record<string, string>

function block(marker: string): string {
  const start = styles.indexOf(`/* palette: ${marker} */`)
  expect(start, `marker for ${marker}`).toBeGreaterThanOrEqual(0)
  const open = styles.indexOf('{', start)
  const close = styles.indexOf('}', open)
  return styles.slice(open + 1, close)
}

function tokens(body: string): Palette {
  return Object.fromEntries(
    [...body.matchAll(/--([a-z0-9-]+):\s*([^;]+);/gu)].map((match) => [match[1] ?? '', (match[2] ?? '').trim()]),
  )
}

const light = tokens(block('light'))
const systemDark = tokens(block('dark (system)'))
const dark = tokens(block('dark'))

function rgb(value: string): [number, number, number] {
  const hex = /^#([0-9a-f]{6})$/iu.exec(value)?.[1]
  if (!hex) {
    throw new Error(`Expected a six-digit hex color, got ${value}`)
  }
  return [0, 2, 4].map((offset) => parseInt(hex.slice(offset, offset + 2), 16)) as [number, number, number]
}

function luminance(value: string): number {
  const [r, g, b] = rgb(value).map((channel) => {
    const srgb = channel / 255
    return srgb <= 0.04045 ? srgb / 12.92 : ((srgb + 0.055) / 1.055) ** 2.4
  }) as [number, number, number]
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

function contrast(palette: Palette, foreground: string, background: string): number {
  const fg = palette[foreground]
  const bg = palette[background]
  if (!fg || !bg) {
    throw new Error(`Missing token --${!fg ? foreground : background}`)
  }
  const [lighter, darker] = [luminance(fg), luminance(bg)].sort((a, b) => b - a) as [number, number]
  return (lighter + 0.05) / (darker + 0.05)
}

const surfaces = ['bg', 'surface', 'surface-raised', 'surface-sunken']

/** Text pairs need 4.5:1 (WCAG 1.4.3); component and focus indicators need 3:1 (1.4.11). */
const textPairs: [string, string][] = [
  ...['text', 'text-strong', 'muted', 'link', 'accent', 'danger-text', 'success-text', 'warning-text'].flatMap((fg) =>
    surfaces.map((bg): [string, string] => [fg, bg]),
  ),
  ...['bg', 'surface'].map((bg): [string, string] => ['link-hover', bg]),
  ['on-accent', 'accent'],
  ['on-accent', 'accent-strong'],
  ['set-badge-text', 'set-badge-bg'],
  ['bg', 'text-strong'],
]
const indicatorPairs: [string, string][] = [
  ...['control-border', 'focus'].flatMap((fg) => surfaces.map((bg): [string, string] => [fg, bg])),
  ...['accent', 'danger', 'warning', 'success', 'info'].flatMap((fg) =>
    ['bg', 'surface'].map((bg): [string, string] => [fg, bg]),
  ),
]

/** A set symbol is a graphic on the set badge, so its rarity tints need 3:1 there (1.4.11). */
const symbolPairs = ['rarity-uncommon', 'rarity-rare', 'rarity-mythic'].map((fg): [string, string] => [fg, 'set-badge-bg'])

describe.each([
  ['light', light],
  ['dark', dark],
] as const)('the %s palette', (_name, palette) => {
  it.each(textPairs)('gives --%s on --%s at least 4.5:1', (foreground, background) => {
    expect(contrast(palette, foreground, background)).toBeGreaterThanOrEqual(4.5)
  })

  it.each(indicatorPairs)('gives --%s against --%s at least 3:1', (foreground, background) => {
    expect(contrast(palette, foreground, background)).toBeGreaterThanOrEqual(3)
  })

  it.each(symbolPairs)('gives a set symbol in --%s on --%s at least 3:1', (foreground, background) => {
    expect(contrast(palette, foreground, background)).toBeGreaterThanOrEqual(3)
  })
})

/**
 * Every background a focus ring can sit on. Rings are outlines drawn outside the focused control
 * (styles.css `:focus-visible`), so they sit on the page, a panel, a card, or a dialog, never on
 * the control's own fill. The one control inside a filled container is the theme control: its
 * checked option is filled with the accent, so the option's label draws the ring around itself,
 * on the header background, and the radio inside draws none (checked below). The accent is
 * therefore not a ring background; e2e `expectVisibleFocus` measures the rendered pairs.
 */
const focusRingBackgrounds = ['bg', 'surface', 'surface-raised', 'surface-sunken']

describe.each([
  ['light', light],
  ['dark', dark],
] as const)('the %s focus ring', (_name, palette) => {
  it.each(focusRingBackgrounds)('gives --focus against --%s at least 3:1', (background) => {
    expect(contrast(palette, 'focus', background)).toBeGreaterThanOrEqual(3)
  })
})

describe('the theme control focus ring', () => {
  it('is drawn by the option label, outside the accent fill, and not by the radio inside it', () => {
    expect(themeControl).toMatch(/\.theme-option:has\(input:checked\) \{[^}]*background: var\(--accent\)/u)
    expect(themeControl).toMatch(
      /\.theme-option:has\(input:focus-visible\) \{\s*outline: var\(--focus-width\) solid var\(--focus\);\s*outline-offset: var\(--focus-offset\);\s*\}/u,
    )
    expect(themeControl).toMatch(/\.theme-option input:focus-visible \{\s*outline: none;\s*\}/u)
  })
})

describe('palette structure', () => {
  it('defines the same tokens in every block, and both dark blocks match', () => {
    expect(Object.keys(light).sort()).toEqual(Object.keys(dark).sort())
    expect(systemDark).toEqual(dark)
  })

  it.each(['set-badge-bg', 'rarity-uncommon', 'rarity-rare', 'rarity-mythic'])('gives --%s one value in every block', (token) => {
    expect(light[token], `--${token} in the light block`).toBeDefined()
    expect(systemDark[token], `--${token} in the dark (system) block`).toBe(light[token])
    expect(dark[token], `--${token} in the dark block`).toBe(light[token])
  })

  it('sets the color scheme in each block', () => {
    expect(block('light')).toContain('color-scheme: light;')
    expect(block('dark (system)')).toContain('color-scheme: dark;')
    expect(block('dark')).toContain('color-scheme: dark;')
  })

  it('applies the dark palette for a dark system unless the light theme is chosen, and for an explicit dark choice', () => {
    expect(styles).toMatch(
      /@media \(prefers-color-scheme: dark\) \{\s*\/\* palette: dark \(system\) \*\/\s*:root:not\(\[data-theme="light"\]\) \{/u,
    )
    expect(styles).toMatch(/\/\* palette: dark \*\/\s*:root\[data-theme="dark"\] \{/u)
  })

  it('matches the shell theme-color metas to each palette background', () => {
    expect(shellHtml).toContain(`<meta name="theme-color" media="(prefers-color-scheme: light)" content="${light['bg']}" />`)
    expect(shellHtml).toContain(`<meta name="theme-color" media="(prefers-color-scheme: dark)" content="${dark['bg']}" />`)
  })
})

describe('color literals', () => {
  const literal = /#[0-9a-f]{3,8}\b|\b(?:rgba?|hsla?|hwb|lab|lch|oklab|oklch)\(|(?<![-\w])(?:white|black)(?![-\w])/giu

  function withoutPalettes(source: string): string {
    let rest = source
    for (const marker of ['light', 'dark (system)', 'dark']) {
      const body = block(marker)
      rest = rest.replace(body, '')
    }
    return rest
  }

  const components = import.meta.glob<string>('/src/**/*.vue', { query: '?raw', import: 'default', eager: true })
  const componentStyles = Object.entries(components).map(([path, source]): [string, string] => [
    path,
    [...source.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/gu)].map((match) => match[1] ?? '').join('\n'),
  ])

  it('finds the component sources', () => {
    expect(componentStyles.length).toBeGreaterThan(10)
  })

  it('keeps literal colors out of styles.css outside the palette blocks', () => {
    expect(withoutPalettes(styles).match(literal)).toBeNull()
  })

  it.each(componentStyles)('keeps literal colors out of %s', (_path, css) => {
    expect(css.match(literal)).toBeNull()
  })

  /** The tokens a style reads without a fallback that the defined set lacks. */
  function undefinedTokens(sources: string[], defined: Set<string>): string[] {
    const used = new Set(sources.flatMap((css) => [...css.matchAll(/var\(\s*--([a-z0-9-]+)\s*\)/gu)].map((match) => match[1] ?? '')))
    return [...used].filter((token) => !defined.has(token))
  }

  /** The references whose fallback is not itself a token reference, as `var(--name, …)` text. */
  function literalFallbacks(sources: string[]): string[] {
    return sources.flatMap((css) =>
      [...css.matchAll(/var\(\s*(--[a-z0-9-]+)\s*,\s*(?=([^,)]*))/gu)]
        .filter((match) => !(match[2] ?? '').startsWith('var(--'))
        .map((match) => `var(${match[1] ?? ''}, ${(match[2] ?? '').trim()}…)`),
    )
  }

  const styleSources = [styles, ...componentStyles.map(([, css]) => css)]

  /** A token read with a fallback, as in `var(--header-block-size, …)`, needs no definition. */
  it('uses only tokens the palettes or the foundations define, or that carry a fallback', () => {
    const defined = new Set([...Object.keys(light), ...Object.keys(declaredTokens(markedBlock('foundations')))])
    expect(undefinedTokens(styleSources, defined)).toEqual([])
  })

  it('gives a token reference only another token reference as its fallback', () => {
    expect(literalFallbacks(styleSources)).toEqual([])
  })

  it('names the undefined token, at any depth of fallback', () => {
    const defined = new Set(['bg', 'space-sm'])
    expect(undefinedTokens(['a { color: var(--nope); gap: var(--space-sm); }', 'b { color: var(--bg); }'], defined)).toEqual(['nope'])
    expect(undefinedTokens(['a { gap: var(--local, var(--missing)); }'], defined)).toEqual(['missing'])
    expect(undefinedTokens(['a { gap: var(--local, var(--space-sm)); }'], defined)).toEqual([])
  })

  it('names a fallback that is not a token reference', () => {
    expect(literalFallbacks(['a { color: var(--nope, red); }'])).toEqual(['var(--nope, red…)'])
    expect(literalFallbacks(['a { gap: var(--one, var(--two, 1rem)); }'])).toEqual(['var(--two, 1rem…)'])
    expect(literalFallbacks(['a { gap: var(--one, var(--two)); margin: var(--three,var(--four)); }'])).toEqual([])
  })
})
