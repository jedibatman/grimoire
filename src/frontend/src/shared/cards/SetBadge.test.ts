import { render } from '@testing-library/vue'
import { describe, expect, it } from 'vitest'
import { defineComponent, h } from 'vue'

import SetBadge from './SetBadge.vue'

const icon = 'https://svgs.scryfall.io/sets/m10.svg'

/** The rendered badges of one app, so their ids share one `useId` sequence as on a page. */
function badges(...props: { iconSvgUri: string | null; rarity?: string | null }[]): HTMLElement[] {
  const { container } = render(
    defineComponent({ render: () => props.map((own, key) => h(SetBadge, { key, setCode: 'm10', ...own })) }),
  )
  return [...container.querySelectorAll<HTMLElement>('.set-badge')]
}

function badge(iconSvgUri: string | null, rarity?: string | null): HTMLElement {
  const [only] = badges(rarity === undefined ? { iconSvgUri } : { iconSvgUri, rarity })
  if (!only) {
    throw new Error('No badge rendered')
  }
  return only
}

describe('the set badge', () => {
  it.each(['uncommon', 'rare', 'mythic', 'MYTHIC'])('tints the symbol of a %s print with a filter of its own', (rarity) => {
    const tinted = badge(icon, rarity)
    expect(tinted.getAttribute('data-rarity')).toBe(rarity.toLowerCase())
    expect(tinted.getAttribute('aria-hidden')).toBe('true')

    const filters = tinted.querySelectorAll('filter')
    expect(filters).toHaveLength(1)
    const id = filters[0]?.id ?? ''
    expect(id).toMatch(/^set-badge-tint-[A-Za-z0-9_-]+$/u)
    expect(filters[0]?.getAttribute('color-interpolation-filters')).toBe('sRGB')
    // In this order: the last one is what the filter draws.
    expect([...(filters[0]?.children ?? [])].map((step) => step.tagName)).toEqual(['feFlood', 'feComposite'])
    const composite = filters[0]?.querySelector('feComposite')
    expect(composite?.getAttribute('in2')).toBe('SourceAlpha')
    expect(composite?.getAttribute('operator')).toBe('in')

    const image = tinted.querySelector('img')
    expect(image?.getAttribute('src')).toBe(icon)
    // jsdom knows the property only by its prefixed name, which Vue then uses.
    expect(image?.getAttribute('style')).toMatch(new RegExp(`^(?:-webkit-)?filter: url\\(["']?#${id}["']?\\);?$`, 'u'))
  })

  it('gives each tinted badge on a page its own filter id', () => {
    const ids = badges({ iconSvgUri: icon, rarity: 'mythic' }, { iconSvgUri: icon, rarity: 'mythic' }).map(
      (tinted) => tinted.querySelector('filter')?.id,
    )
    expect(ids).toHaveLength(2)
    expect(new Set(ids).size).toBe(2)
  })

  it('follows its print when the page shows another one', async () => {
    const { container, rerender } = render(SetBadge, { props: { setCode: 'm10', iconSvgUri: icon, rarity: 'mythic' } })
    const drawn = () => ({
      rarity: container.querySelector('.set-badge')?.getAttribute('data-rarity') ?? null,
      filter: container.querySelector('filter')?.id ?? null,
      styled: container.querySelector('img')?.hasAttribute('style') ?? false,
    })
    const first = drawn()
    expect(first).toEqual({ rarity: 'mythic', filter: expect.stringMatching(/^set-badge-tint-/u), styled: true })

    await rerender({ rarity: 'rare' })
    expect(drawn()).toEqual({ ...first, rarity: 'rare' })
    await rerender({ rarity: 'common' })
    expect(drawn()).toEqual({ rarity: null, filter: null, styled: false })
    await rerender({ rarity: 'mythic' })
    expect(drawn()).toEqual(first)
    await rerender({ iconSvgUri: null })
    expect(drawn()).toEqual({ rarity: null, filter: null, styled: false })
  })

  it.each(['common', 'special', 'bonus', null, undefined])('leaves the symbol of a print of rarity %s in its own colors', (rarity) => {
    const plain = badge(icon, rarity)
    expect(plain.hasAttribute('data-rarity')).toBe(false)
    expect(plain.querySelector('svg')).toBeNull()
    expect(plain.querySelector('img')?.hasAttribute('style')).toBe(false)
  })

  it('shows the code, untinted, when the set has no symbol', () => {
    const fallback = badge(null, 'mythic')
    expect(fallback.querySelector('.set-badge-code')?.getAttribute('data-code')).toBe('M10')
    expect(fallback.querySelector('img')).toBeNull()
    expect(fallback.hasAttribute('data-rarity')).toBe(false)
    expect(fallback.querySelector('svg')).toBeNull()
  })
})
