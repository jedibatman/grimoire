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
} from './styleSources'

describe('declarations', () => {
  it('reads each declaration of a rule', () => {
    expect(declarations('a { color: red; margin: 0 }')).toEqual([
      { property: 'color', value: 'red', media: null },
      { property: 'margin', value: '0', media: null },
    ])
  })

  it('strips comments, including one that holds braces and semicolons', () => {
    const css = '/* a { gap: 9rem; } */ a { /* gap: 8rem; */ gap: var(--space-sm); /* } */ }'
    expect(declarations(css)).toEqual([{ property: 'gap', value: 'var(--space-sm)', media: null }])
  })

  it('keeps nested functions and their commas and semicolons whole', () => {
    const css = `a {
      padding-inline: max(var(--space-lg), (100% - var(--content-width)) / 2);
      background: url("data:image/svg+xml;charset=utf8,%3Csvg%3E{}");
    }`
    expect(declarations(css).map(({ value }) => value)).toEqual([
      'max(var(--space-lg), (100% - var(--content-width)) / 2)',
      'url("data:image/svg+xml;charset=utf8,%3Csvg%3E{}")',
    ])
  })

  it('keeps a multi-value shorthand whole and joins a value wrapped over lines', () => {
    const css = 'a {\n  padding: 0.5rem  1rem\n    0.25rem;\n  font-family:\n    Inter,\n    sans-serif;\n}'
    expect(declarations(css).map(({ value }) => value)).toEqual(['0.5rem 1rem 0.25rem', 'Inter, sans-serif'])
  })

  it('names the media condition of a declaration inside a media block, nested or not', () => {
    const css = `
      a { gap: 0; }
      @media (width >= 48rem) {
        a { gap: 1px; }
        @media (prefers-reduced-motion: no-preference) {
          a { transition: none; }
        }
      }
      @supports (display: grid) { a { margin: auto; } }
    `
    expect(declarations(css)).toEqual([
      { property: 'gap', value: '0', media: null },
      { property: 'gap', value: '1px', media: '(width >= 48rem)' },
      {
        property: 'transition',
        value: 'none',
        media: '(width >= 48rem) and (prefers-reduced-motion: no-preference)',
      },
      { property: 'margin', value: 'auto', media: null },
    ])
  })

  it('follows rules nested inside a rule and selectors that hold colons, strings, and brackets', () => {
    const css = 'a:not([data-x="{;"]):hover { color: blue; &:focus { outline: none; } margin: 0; }'
    expect(declarations(css).map(({ property }) => property)).toEqual(['color', 'outline', 'margin'])
  })

  it('leaves font-face descriptors out, since they are not property declarations', () => {
    const css = '@font-face { font-family: "Loaded Face"; src: url(a.woff2); } a { font-family: inherit; }'
    expect(declarations(css)).toEqual([{ property: 'font-family', value: 'inherit', media: null }])
  })

  it('skips at-rule statements', () => {
    expect(declarations('@import "a.css"; a { margin: 0; }')).toHaveLength(1)
  })

  it.each([
    ['an unclosed block', 'a { margin: 0;'],
    ['a stray closing brace', 'a { margin: 0; } }'],
    ['an unclosed comment', 'a { margin: 0; } /* open'],
    ['an unclosed string', 'a { content: "open; }'],
    ['an unclosed function', 'a { margin: calc(1px + 2px; }'],
    ['a stray closing parenthesis', 'a { margin: 1px); }'],
    ['a declaration outside any rule', 'margin: 0; a { gap: 0; }'],
    ['a declaration without a colon', 'a { margin 0; }'],
    ['a declaration without a value', 'a { margin: ; }'],
    ['a property that is not a name', 'a { 1margin: 0; }'],
    ['a block without a selector', '{ margin: 0; }'],
    ['text left over after the last rule', 'a { margin: 0; } b'],
  ])('throws on %s', (_name, css) => {
    expect(() => declarations(css)).toThrow()
  })
})

describe('mediaPreludes', () => {
  it('lists every media condition, nested ones included, and no other at-rule', () => {
    const css = `
      @media (width >= 40rem) and (width < 60rem) { a { gap: 0; } @media (prefers-color-scheme: dark) { a { gap: 0; } } }
      @supports (display: grid) { a { gap: 0; } }
      @media (max-width: 767px) { a { gap: 0; } }
    `
    expect(mediaPreludes(css)).toEqual([
      '(width >= 40rem) and (width < 60rem)',
      '(prefers-color-scheme: dark)',
      '(max-width: 767px)',
    ])
  })
})

describe('declaredTokens', () => {
  it('reads custom properties from a block body, digits in names included', () => {
    expect(declaredTokens('color-scheme: light;\n  --bg: #fff;\n  --space-2: 0.5rem;')).toEqual({
      bg: '#fff',
      'space-2': '0.5rem',
    })
  })

  it('reads custom properties from whole rules, with a wrapped value joined', () => {
    expect(declaredTokens('a { --font-x:\n    Georgia,\n    serif; color: red; } @media (width >= 48rem) { b { --y: 0; } }')).toEqual({
      'font-x': 'Georgia, serif',
      y: '0',
    })
  })
})

describe('fontFaceFamilies', () => {
  it('lists the families the font-face rules load, without quotes', () => {
    const css = '@font-face { font-family: "Loaded Face"; src: url(a.woff2); } @font-face { font-family: Plain; }'
    expect(fontFaceFamilies(css)).toEqual(['Loaded Face', 'Plain'])
  })
})

describe('styleText', () => {
  it('joins every style block of a component, whatever its attributes', () => {
    const source = [
      '<template><p style="margin: 9rem">x</p></template>',
      '<style scoped>',
      '.a { gap: 0; }',
      '</style>',
      '<style lang="css">',
      '.b { gap: 1px; }',
      '</style>',
    ].join('\n')
    expect(declarations(styleText(source)).map(({ value }) => value)).toEqual(['0', '1px'])
  })

  it('is empty for a component without a style block', () => {
    expect(styleText('<template><p>x</p></template>')).toBe('')
  })
})

describe('the style sources', () => {
  it('reads styles.css and every component', () => {
    expect(styles).toContain('/* palette: light */')
    expect(componentStyles.length).toBeGreaterThan(10)
    expect(componentStyles.map(([path]) => path)).toContain('/src/app/ThemeControl.vue')
  })

  it('parses every style source', () => {
    expect(() => declarations(styles)).not.toThrow()
    for (const [, css] of componentStyles) {
      expect(() => declarations(css)).not.toThrow()
    }
  })
})

describe('markedBlock', () => {
  it('returns the body of the block after a marker', () => {
    expect(markedBlock('palette: light')).toContain('color-scheme: light;')
    expect(markedBlock('palette: dark (system)')).toContain('color-scheme: dark;')
    expect(markedBlock('palette: dark')).not.toContain('@media')
  })

  it('throws when the marker is missing', () => {
    expect(() => markedBlock('no such block')).toThrow()
  })
})

describe('governedGroup', () => {
  it.each([
    ['font', 'font'],
    ['font-family', 'font'],
    ['font-size', 'font'],
    ['font-weight', 'font'],
    ['line-height', 'line-height'],
    ['letter-spacing', 'letter-spacing'],
    ['gap', 'gap'],
    ['row-gap', 'gap'],
    ['column-gap', 'gap'],
    ['grid-gap', 'gap'],
    ['grid-row-gap', 'gap'],
    ['grid-column-gap', 'gap'],
    ['-webkit-box-shadow', 'box-shadow'],
    ['-moz-box-shadow', 'box-shadow'],
    ['-webkit-transition', 'transition'],
    ['-webkit-transition-duration', 'transition'],
    ['-webkit-animation', 'animation'],
    ['-moz-animation-duration', 'animation'],
    ['-webkit-border-radius', 'border-radius'],
    ['padding', 'padding'],
    ['padding-left', 'padding'],
    ['padding-block', 'padding'],
    ['padding-inline-end', 'padding'],
    ['scroll-padding-top', 'padding'],
    ['margin', 'margin'],
    ['margin-top', 'margin'],
    ['margin-block-end', 'margin'],
    ['scroll-margin-top', 'margin'],
    ['border-radius', 'border-radius'],
    ['border-top-left-radius', 'border-radius'],
    ['border-start-start-radius', 'border-radius'],
    ['box-shadow', 'box-shadow'],
    ['z-index', 'z-index'],
    ['transition', 'transition'],
    ['transition-duration', 'transition'],
    ['transition-timing-function', 'transition'],
    ['animation', 'animation'],
    ['animation-duration', 'animation'],
    ['outline', 'outline'],
    ['outline-width', 'outline'],
    ['outline-offset', 'outline'],
    ['border', 'border'],
    ['border-width', 'border'],
    ['border-left', 'border'],
    ['border-bottom-width', 'border'],
    ['border-block', 'border'],
    ['border-inline-start', 'border'],
    ['border-inline-start-width', 'border'],
  ])('puts %s in the %s group', (property, group) => {
    expect(governedGroup(property)).toBe(group)
  })

  it.each(['width', 'min-height', 'inset', 'top', 'border-color', 'border-style', 'outline-color', 'font-style', 'color', 'flex-basis', 'transform', '--radius-lg', '-webkit-line-clamp', '-webkit-text-size-adjust', 'grid-template-columns', 'grid-area'])(
    'leaves %s ungoverned',
    (property) => {
      expect(governedGroup(property)).toBeNull()
    },
  )
})

describe('the allowed lists', () => {
  it('has a list for every group and one for every governed property', () => {
    const groups = [
      'font',
      'line-height',
      'letter-spacing',
      'gap',
      'padding',
      'margin',
      'border-radius',
      'box-shadow',
      'z-index',
      'transition',
      'animation',
      'outline',
      'border',
    ]
    expect(Object.keys(allowedLiterals).sort()).toEqual(['every governed property', ...groups].sort())
  })

  it('names the system fonts the specification lists', () => {
    expect(systemFonts).toEqual([
      '-apple-system',
      'BlinkMacSystemFont',
      'Segoe UI',
      'Georgia',
      'Times New Roman',
      'SFMono-Regular',
      'Menlo',
      'Consolas',
    ])
  })
})
