import type { Page } from '@playwright/test'

import {
  alphaCardId,
  catalogStatus,
  expect,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  server,
  test,
} from './support/fixtures'

interface FocusStop {
  name: string
  visibleFocus: boolean
  onScreen: boolean
}

/** Describes the focused element, or returns null once focus has left the document. */
async function focusStop(page: Page): Promise<FocusStop | null> {
  return page.evaluate(async () => {
    const element = document.activeElement
    if (!(element instanceof HTMLElement) || element === document.body) {
      return null
    }
    // Let focus transitions (the skip link slides in) settle before measuring.
    await Promise.all(element.getAnimations().map((animation) => animation.finished))
    const style = getComputedStyle(element)
    const rect = element.getBoundingClientRect()
    // Approximate the accessible name: aria-label, else text without aria-hidden parts.
    const visibleText = () => {
      const copy = element.cloneNode(true) as HTMLElement
      copy.querySelectorAll('[aria-hidden="true"]').forEach((hidden) => hidden.remove())
      return copy.textContent?.replace(/\s+/g, ' ').trim()
    }
    const label =
      element.getAttribute('aria-label') ??
      (element instanceof HTMLInputElement ? `input#${element.id}` : visibleText())
    return {
      name: `${element.tagName.toLowerCase()}:${label ?? ''}`,
      visibleFocus:
        (style.outlineStyle !== 'none' && Number.parseFloat(style.outlineWidth) > 0) ||
        style.boxShadow !== 'none',
      onScreen:
        rect.width > 0 &&
        rect.height > 0 &&
        rect.bottom > 0 &&
        rect.right > 0 &&
        rect.top < window.innerHeight &&
        rect.left < window.innerWidth,
    }
  })
}

test.describe('catalog navigation', () => {
  test.use({ catalogServer: 'available' })

  test('keyboard traversal keeps focus visible, has no trap, and Enter opens a detail', async ({
    page,
  }) => {
    await page.goto(new URL('/catalog', server('available')).href)
    await expect(catalogStatus(page)).toHaveText('Showing 20 cards on page 1.')

    const stops: FocusStop[] = []
    let leftDocument = false
    for (let presses = 0; presses < 80; presses += 1) {
      await page.keyboard.press('Tab')
      const stop = await focusStop(page)
      if (stop === null || (stops.length > 0 && stop.name === stops[0]?.name)) {
        leftDocument = true
        break
      }
      stops.push(stop)
    }

    expect(leftDocument, 'Tab never left the page: keyboard trap').toBe(true)
    for (const stop of stops) {
      expect(stop.visibleFocus, `no visible focus on ${stop.name}`).toBe(true)
      expect(stop.onScreen, `${stop.name} focused off screen`).toBe(true)
    }

    // Logical order: skip link, header (with sign-out), search, results, pagination.
    const names = stops.map((stop) => stop.name)
    const order = [
      'a:Skip To Main Content',
      'a:Grimoire',
      'a:Workspace',
      'a:Catalog',
      'button:Sign Out',
      'input:input#catalog-search',
      'button:Search',
      'a:Alpha Card',
      'a:Next Page',
    ].map((name) => names.indexOf(name))
    expect(order, names.join(' → ')).not.toContain(-1)
    expect(order).toEqual([...order].sort((left, right) => left - right))

    // Tab from the search field reaches the first result; Enter opens it.
    await page.locator('#catalog-search').focus()
    await page.keyboard.press('Tab')
    await page.keyboard.press('Tab')
    const firstResult = page.getByRole('region', { name: 'Catalog results' }).getByRole('link').first()
    await expect(firstResult).toBeFocused()
    const cardName = (await firstResult.textContent())?.trim() ?? ''
    await page.keyboard.press('Enter')

    await expect(page).toHaveURL(/\/catalog\/cards\/[0-9a-f-]{36}$/)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(cardName)
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
  })

  test('direct load and refresh of a search URL rebuild the same state', async ({ page }) => {
    await page.goto(new URL('/catalog?q=paged', server('available')).href)
    await expect(catalogStatus(page)).toHaveText('Showing 20 cards for “paged” on page 1.')
    await expect(page.getByRole('searchbox', { name: 'Search card names' })).toHaveValue('paged')

    await page.reload()
    await expect(catalogStatus(page)).toHaveText('Showing 20 cards for “paged” on page 1.')
    await expect(page.getByRole('searchbox', { name: 'Search card names' })).toHaveValue('paged')

    await page.getByRole('link', { name: 'Next Page' }).click()
    await expect(page).toHaveURL(/\/catalog\?q=paged&page=2$/)
    await expect(catalogStatus(page)).toHaveText('Showing 2 cards for “paged” on page 2.')

    await page.reload()
    await expect(catalogStatus(page)).toHaveText('Showing 2 cards for “paged” on page 2.')
    await expect(page.getByRole('link', { name: 'Previous Page' })).toBeVisible()
    await expectNoHorizontalOverflow(page)
    await expectNoClientSecrets(page, 'signed-in')
  })

  test('direct load and refresh of a detail URL', async ({ page }) => {
    const response = await page.goto(
      new URL(`/catalog/cards/${alphaCardId}`, server('available')).href,
    )
    expect(response?.status()).toBe(200)
    expect(response?.headers()['content-type']).toContain('text/html')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')

    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')
    await expect(catalogStatus(page)).toHaveText('Showing Alpha Card.')
  })

  test('searching and browsing leave no secrets in storage, cookies, or the URL', async ({
    page,
  }) => {
    await page.goto(new URL('/catalog', server('available')).href)
    await page.getByRole('searchbox', { name: 'Search card names' }).fill('alpha')
    await page.getByRole('button', { name: 'Search' }).click()
    await expect(page).toHaveURL(/\/catalog\?q=alpha$/)
    await expect(catalogStatus(page)).toHaveText('Showing 2 cards for “alpha” on page 1.')
    await expectNoClientSecrets(page, 'signed-in')

    await page.getByRole('link', { name: 'Alpha Card' }).first().click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')
    await expectNoClientSecrets(page, 'signed-in')

    await page.getByRole('link', { name: 'Back To Catalog' }).click()
    await expect(page).toHaveURL(/\/catalog\?q=alpha$/)
    await expectNoClientSecrets(page, 'signed-in')
  })
})
