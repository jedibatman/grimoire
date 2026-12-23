import type { Locator, Page } from '@playwright/test'

import { boltCardId, boltFeaturedPrintId, expect, server, test } from './support/fixtures'

// The set badge's rarity tint as the browser draws it, over the catalog read fixture on the
// `available` server. The fixtures answer every set symbol with a gray rectangle, so a badge whose
// tint is not drawn reads that gray. The unit test covers the markup.

/** Lightning Bolt prints of the fixture, one of each rarity. */
const prints = [
  { print: 'TLE #32', id: boltFeaturedPrintId, rarity: 'mythic' },
  { print: 'STA #105', id: 'b14fae63-2e82-49c1-8e62-d84a65f27479', rarity: 'rare' },
  { print: 'CLU #141', id: '77c6fa74-5543-42ac-9ead-0e890b188e99', rarity: 'uncommon' },
  { print: 'SLD #IFIYW-2', id: 'dc12105d-7536-429b-9510-4f56bfc0c497', rarity: null },
] as const

/** The fixtures' placeholder image, `#555`. */
const untinted = [0x55, 0x55, 0x55]

/** The color `token` has on the page, from its six-digit hex value. */
async function tokenColor(page: Page, token: string): Promise<number[]> {
  const value = await page.evaluate((name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim(), token)
  expect(value, token).toMatch(/^#[0-9a-f]{6}$/iu)
  return [1, 3, 5].map((offset) => parseInt(value.slice(offset, offset + 2), 16))
}

/**
 * Two pixels of `image` as drawn, once it has loaded: the center, inside the symbol, and the
 * middle of the left edge. The placeholder is taller than it is wide, so that edge is the badge
 * showing beside the symbol, which a filter that fills its whole box would cover.
 */
async function drawnPixels(page: Page, image: Locator): Promise<{ center: number[]; edge: number[] }> {
  await image.scrollIntoViewIfNeeded()
  await expect
    .poll(() => image.evaluate((element) => element instanceof HTMLImageElement && element.complete && element.naturalWidth > 0))
    .toBe(true)
  const png = (await image.screenshot()).toString('base64')
  return page.evaluate(async (data) => {
    const bytes = Uint8Array.from(atob(data), (character) => character.charCodeAt(0))
    const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/png' }))
    const canvas = document.createElement('canvas')
    canvas.width = bitmap.width
    canvas.height = bitmap.height
    const context = canvas.getContext('2d')
    if (!context) {
      throw new Error('No 2D canvas')
    }
    context.drawImage(bitmap, 0, 0)
    const pixel = (x: number) => [...context.getImageData(x, Math.floor(bitmap.height / 2), 1, 1).data].slice(0, 3)
    return { center: pixel(Math.floor(bitmap.width / 2)), edge: pixel(1) }
  }, png)
}

function expectColor(actual: number[], expected: number[], what: string): void {
  const message = `${what}: drawn ${actual.join(' ')}, expected ${expected.join(' ')}`
  expect(actual, message).toHaveLength(3)
  expect(Math.max(...actual.map((channel, index) => Math.abs(channel - (expected[index] ?? NaN)))), message).toBeLessThanOrEqual(3)
}

test.describe('set badge rarity', () => {
  test.use({ catalogServer: 'available' })

  for (const theme of ['light', 'dark'] as const) {
    test(`print rows draw their set symbol in the rarity tint, ${theme} theme`, async ({ page }) => {
      const symbolRequests: string[] = []
      page.on('request', (request) => {
        if (new URL(request.url()).hostname === 'svgs.scryfall.io') {
          symbolRequests.push(request.resourceType())
        }
      })
      await page.emulateMedia({ colorScheme: theme })
      await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}`, server('available')).href)
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      // Rules support loads above the prints and moves them when it answers.
      await expect(page.locator('#rules-support')).toHaveAttribute('aria-busy', 'false')
      const badge = await tokenColor(page, '--set-badge-bg')
      for (const { print, id, rarity } of prints) {
        const image = page.locator(`a.print-row[href*="${id}"] .set-badge img`)
        await expect(image, print).toHaveCount(1)
        const expected = rarity === null ? untinted : await tokenColor(page, `--rarity-${rarity}`)
        const drawn = await drawnPixels(page, image)
        expectColor(drawn.center, expected, print)
        expectColor(drawn.edge, badge, `${print}, beside the symbol`)
      }
      expect(new Set(symbolRequests), 'how set symbols are requested').toEqual(new Set(['image']))
    })
  }

  test('the featured print and the add form carry the rarity', async ({ page }) => {
    await page.goto(new URL(`/catalog/mtg/prints/${boltFeaturedPrintId}`, server('available')).href)
    await expect(page.locator('.featured-facts .set-badge')).toHaveAttribute('data-rarity', 'mythic')
    await page.getByRole('button', { name: 'Add this print' }).click()
    const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
    await expect(dialog.locator('.set-badge')).toHaveAttribute('data-rarity', 'mythic')
  })
})
