import type { Page } from '@playwright/test'

import {
  boltCardId,
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  noticeStack,
  server,
  signIn,
  test,
  uniqueEmail,
} from './support/fixtures'

// Collection lookup accessibility rows, in light and dark at both viewport projects. Each row runs
// axe and checks for sideways scrolling once its state shows, with the resolved `data-theme`
// matching the scheme.
//
// | Row                                   | How it is reached                                                   |
// | ------------------------------------- | ------------------------------------------------------------------- |
// | Collection search, matches            | `/cards?q=bolt` as the seeded collection fixture owner              |
// | Collection search, no match           | `/cards?q=` with text no group matches                              |
// | Catalog search with counts            | `/catalog/mtg/cards?q=bolt` as the fixture owner                    |
// | Catalog detail with an Add One notice | a fresh user presses Add One on Lightning Bolt's featured print     |
// | Quick Add, open listbox and a log     | the same fresh user adds one card, then types a second name         |

type ColorScheme = 'light' | 'dark'

const schemes: readonly ColorScheme[] = ['light', 'dark']

test.describe.configure({ mode: 'parallel' })

async function expectRow(page: Page, scheme: ColorScheme): Promise<void> {
  await expect(page.locator('html')).toHaveAttribute('data-theme', scheme)
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
}

test.describe('collection lookup reads, seeded fixture owner', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'collection-owner' })

  function at(path: string): string {
    return new URL(path, server('available')).href
  }

  for (const scheme of schemes) {
    test(`collection search with matches and with none, and catalog counts, ${scheme}`, async ({ page }) => {
      await page.emulateMedia({ colorScheme: scheme })

      await page.goto(at('/cards?q=bolt'))
      await expect(page.locator('.card-row-name')).toHaveText(['Lightning Bolt'])
      await expect(page.locator('mark.search-match').first()).toBeVisible()
      await expectRow(page, scheme)

      await page.goto(at('/cards?q=no%20such%20card'))
      await expect(page.getByRole('heading', { level: 2, name: 'No Matching Cards' })).toBeVisible()
      await expectRow(page, scheme)

      await page.goto(at('/catalog/mtg/cards?q=bolt'))
      await expect(page.getByRole('link', { name: /^Owned: \d+, Lightning Bolt in your collection$/u })).toBeVisible()
      await expectRow(page, scheme)
    })
  }
})

test.describe('collection lookup writes, fresh user', () => {
  function at(path: string): string {
    return new URL(path, server('accounts')).href
  }

  for (const scheme of schemes) {
    test(`catalog detail with an Add One notice, and Quick Add with an open listbox and a log, ${scheme}`, async ({ page }) => {
      await page.emulateMedia({ colorScheme: scheme })
      await signIn(page, server('accounts'), { email: uniqueEmail(`lookup-a11y-${scheme}`) })

      await page.goto(at(`/catalog/mtg/cards/${boltCardId}`))
      const featured = page.locator('.featured-panel')
      await expect(featured.locator('.owned-count')).toHaveText('Not Owned')
      await featured.getByRole('button', { name: 'Add One TLE #32' }).click()
      await expect(noticeStack(page)).toContainText('Added 1 Lightning Bolt (TLE #32). You now own 1.')
      await expect(page.locator('.print-ownership .owned-count').first()).toBeVisible()
      await expectRow(page, scheme)

      await page.goto(at('/cards/quick-add'))
      const cardName = page.getByRole('combobox', { name: 'Card Name' })
      await cardName.fill('counterspell')
      await expect(page.locator('#quick-add-options [aria-selected="true"]')).toContainText('Counterspell')
      await cardName.press('Enter')
      await expect(page.getByRole('region', { name: 'Added This Visit' }).locator('li')).toHaveCount(1)
      await cardName.fill('lightning')
      await expect(cardName).toHaveAttribute('aria-expanded', 'true')
      await expect(page.locator('#quick-add-options [aria-selected="true"]')).toContainText('Owned')
      await expectRow(page, scheme)
    })
  }
})
