import stylesSource from './styles.css?raw'

/**
 * The style sources the design checks read: styles.css and every component's style blocks, with a
 * small text tokenizer that turns them into declarations. The tokenizer throws on input it cannot
 * follow, so a check built on it fails instead of passing over what it could not read.
 */

export interface Declaration {
  property: string
  value: string
  /** The enclosing media conditions, joined with `and`; null outside any media block. */
  media: string | null
}

/** The text of styles.css. */
export const styles: string = stylesSource

/** Every style block of one component source, joined. */
export function styleText(source: string): string {
  return [...source.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gu)].map((match) => match[1] ?? '').join('\n')
}

const components = import.meta.glob<string>('/src/**/*.vue', { query: '?raw', import: 'default', eager: true })

/** Each component's path and its joined style blocks. */
export const componentStyles: [path: string, css: string][] = Object.entries(components).map(
  ([path, source]): [string, string] => [path, styleText(source)],
)

/** The index just past a string that opens at `start`. */
function stringEnd(text: string, start: number): number {
  const quote = text[start]
  for (let index = start + 1; index < text.length; index += 1) {
    const char = text[index]
    if (char === '\\') {
      index += 1
    } else if (char === '\n') {
      break
    } else if (char === quote) {
      return index + 1
    }
  }
  throw new Error(`Unclosed string at offset ${String(start)}: ${text.slice(start, start + 40)}`)
}

function isQuote(char: string | undefined): boolean {
  return char === '"' || char === "'"
}

function stripComments(css: string): string {
  let result = ''
  let index = 0
  while (index < css.length) {
    if (isQuote(css[index])) {
      const end = stringEnd(css, index)
      result += css.slice(index, end)
      index = end
    } else if (css.startsWith('/*', index)) {
      const end = css.indexOf('*/', index + 2)
      if (end < 0) {
        throw new Error(`Unclosed comment at offset ${String(index)}`)
      }
      result += ' '
      index = end + 2
    } else {
      result += css[index] ?? ''
      index += 1
    }
  }
  return result
}

/** The index of the brace that closes the one at `open`, in text without comments. */
function closingBrace(text: string, open: number): number {
  let depth = 0
  let index = open
  while (index < text.length) {
    const char = text[index]
    if (isQuote(char)) {
      index = stringEnd(text, index)
      continue
    }
    if (char === '{') {
      depth += 1
    } else if (char === '}') {
      depth -= 1
      if (depth === 0) {
        return index
      }
    }
    index += 1
  }
  throw new Error(`Unclosed block: ${text.slice(open, open + 40)}`)
}

interface Parsed {
  declarations: Declaration[]
  media: string[]
  fontFaces: string[]
}

const propertyName = /^(?:--[a-z0-9_-]+|-?[a-z][a-z0-9-]*)$/iu

function walk(text: string, media: string | null, inRule: boolean, out: Parsed): void {
  let start = 0
  let parentheses = 0
  let index = 0

  const statement = (end: number): void => {
    const source = text.slice(start, end).trim()
    if (source === '' || source.startsWith('@')) {
      return
    }
    if (!inRule) {
      throw new Error(`Text outside any rule: ${source.slice(0, 60)}`)
    }
    const colon = source.indexOf(':')
    const property = colon < 0 ? '' : source.slice(0, colon).trim()
    const value = colon < 0 ? '' : source.slice(colon + 1).trim().replace(/\s+/gu, ' ')
    if (!propertyName.test(property) || value === '') {
      throw new Error(`Not a declaration: ${source.slice(0, 60)}`)
    }
    out.declarations.push({ property: property.startsWith('--') ? property : property.toLowerCase(), value, media })
  }

  while (index < text.length) {
    const char = text[index]
    if (isQuote(char)) {
      index = stringEnd(text, index)
      continue
    }
    if (char === '(') {
      parentheses += 1
    } else if (char === ')') {
      parentheses -= 1
      if (parentheses < 0) {
        throw new Error(`Unmatched parenthesis: ${text.slice(start, index + 1).trim().slice(0, 60)}`)
      }
    } else if (parentheses === 0 && char === ';') {
      statement(index)
      start = index + 1
    } else if (parentheses === 0 && char === '}') {
      throw new Error(`Unmatched closing brace after: ${text.slice(start, index).trim().slice(0, 60)}`)
    } else if (parentheses === 0 && char === '{') {
      const prelude = text.slice(start, index).trim().replace(/\s+/gu, ' ')
      const close = closingBrace(text, index)
      const body = text.slice(index + 1, close)
      if (prelude === '') {
        throw new Error(`Block without a selector: ${body.trim().slice(0, 60)}`)
      }
      if (/^@media\b/iu.test(prelude)) {
        const condition = prelude.slice('@media'.length).trim()
        out.media.push(condition)
        walk(body, media === null ? condition : `${media} and ${condition}`, inRule, out)
      } else if (/^@font-face\b/iu.test(prelude)) {
        out.fontFaces.push(body)
      } else {
        walk(body, media, inRule || !prelude.startsWith('@'), out)
      }
      index = close
      start = close + 1
    }
    index += 1
  }

  if (parentheses !== 0) {
    throw new Error(`Unclosed parenthesis: ${text.slice(start).trim().slice(0, 60)}`)
  }
  if (text.slice(start).trim() !== '') {
    if (!inRule) {
      throw new Error(`Text outside any rule: ${text.slice(start).trim().slice(0, 60)}`)
    }
    statement(text.length)
  }
}

function parse(css: string, inRule: boolean): Parsed {
  const out: Parsed = { declarations: [], media: [], fontFaces: [] }
  walk(stripComments(css), null, inRule, out)
  return out
}

/** Every declaration in a style sheet, in order. Font-face descriptors are not declarations. */
export function declarations(css: string): Declaration[] {
  return parse(css, false).declarations
}

/** The condition text of every `@media` block, nested ones included. */
export function mediaPreludes(css: string): string[] {
  return parse(css, false).media
}

/** Custom property names (without `--`) to values, from a style sheet or from a bare block body. */
export function declaredTokens(css: string): Record<string, string> {
  return Object.fromEntries(
    parse(css, true)
      .declarations.filter(({ property }) => property.startsWith('--'))
      .map(({ property, value }) => [property.slice(2), value]),
  )
}

/** The family each `@font-face` rule loads, without quotes. */
export function fontFaceFamilies(css: string): string[] {
  return parse(css, false).fontFaces.flatMap((body) =>
    parse(body, true)
      .declarations.filter(({ property }) => property === 'font-family')
      .map(({ value }) => value.replace(/^(["'])(.*)\1$/u, '$2')),
  )
}

/** The body of the block in styles.css that follows the comment marker. */
export function markedBlock(marker: string): string {
  const comment = `/* ${marker} */`
  const start = styles.indexOf(comment)
  if (start < 0) {
    throw new Error(`styles.css has no block marked ${comment}`)
  }
  const afterMarker = start + comment.length
  const open = styles.indexOf('{', afterMarker)
  if (open < 0) {
    throw new Error(`No block follows ${comment}`)
  }
  const rest = stripComments(styles.slice(open))
  return rest.slice(1, closingBrace(rest, 0))
}

/**
 * The groups of governed properties. A property outside every group is free: widths, heights,
 * insets, grid templates, colours, and border and outline colours and styles set on their own.
 */
const side = '(?:-(?:top|right|bottom|left|block|inline)(?:-(?:start|end))?)?'
const governedGroups = {
  font: /^font(?:-family|-size|-weight)?$/u,
  'line-height': /^line-height$/u,
  'letter-spacing': /^letter-spacing$/u,
  gap: /^(?:grid-)?(?:row-|column-)?gap$/u,
  padding: new RegExp(`^(?:scroll-)?padding${side}$`, 'u'),
  margin: new RegExp(`^(?:scroll-)?margin${side}$`, 'u'),
  'border-radius': /^border(?:-(?:top|bottom|start|end)-(?:left|right|start|end))?-radius$/u,
  'box-shadow': /^box-shadow$/u,
  'z-index': /^z-index$/u,
  transition: /^transition(?:-duration|-timing-function)?$/u,
  animation: /^animation(?:-duration)?$/u,
  outline: /^outline(?:-width|-offset)?$/u,
  border: new RegExp(`^border${side}(?:-width)?$`, 'u'),
} as const

export type GovernedGroup = keyof typeof governedGroups

/**
 * The group that governs a property, or null when the property is free. A `-webkit-` or `-moz-`
 * prefix is ignored, and the older `grid-gap` names count as gaps.
 */
export function governedGroup(prefixed: string): GovernedGroup | null {
  const property = prefixed.replace(/^-(?:webkit|moz)-/u, '')
  for (const [group, pattern] of Object.entries(governedGroups) as [GovernedGroup, RegExp][]) {
    if (pattern.test(property)) {
      return group
    }
  }
  return null
}

const hairlines = ['1px', '-1px', '2px'] as const
const lineStyles = ['none', 'solid', 'dashed', 'dotted', 'currentColor'] as const

/**
 * What a governed value may hold besides token references and the math functions `calc()`,
 * `min()`, `max()`, and `clamp()`: the literals allowed everywhere, then the extra literals per
 * group. `<percentage>` stands for any percentage and `<property-name>` for the name of the
 * property a transition animates. Everything else fails the check in foundations.test.ts.
 */
export const allowedLiterals: Record<'every governed property' | GovernedGroup, readonly string[]> = {
  'every governed property': ['0', 'inherit', 'initial', 'unset', 'revert'],
  font: [],
  'line-height': ['normal'],
  'letter-spacing': ['normal'],
  gap: ['normal', ...hairlines, '<percentage>'],
  padding: ['<percentage>'],
  margin: ['auto', ...hairlines, '<percentage>'],
  'border-radius': ['<percentage>'],
  'box-shadow': ['none'],
  'z-index': [],
  transition: ['none', '<property-name>'],
  animation: ['none'],
  outline: [...lineStyles, ...hairlines],
  border: [...lineStyles, ...hairlines],
}

/** The fonts a font family token may name without the application loading them. */
export const systemFonts: readonly string[] = [
  '-apple-system',
  'BlinkMacSystemFont',
  'Segoe UI',
  'Georgia',
  'Times New Roman',
  'SFMono-Regular',
  'Menlo',
  'Consolas',
]
