import type { Page } from '@playwright/test'

import {
  alphaCardId,
  catalogListPath,
  catalogStatus,
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectVisibleFocus,
  realProblem,
  server,
  test,
} from './support/fixtures'

const listRequest = (url: URL) => url.pathname === catalogListPath
const unknownCardId = '2fffffff-ffff-4fff-8fff-ffffffffffff'

async function expectCheckedState(page: Page): Promise<void> {
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
  await expectNoClientSecrets(page, 'signed-in')
}

test.describe('unavailable catalog states', { tag: '@absent' }, () => {
  test.use({ catalogServer: 'absent' })

  test('absent: explains the local connection step', async ({ page }) => {
    await page.goto(new URL('/catalog', server('absent')).href)

    await expect(page.getByRole('heading', { level: 2 })).toHaveText('No Legacy Catalog Found')
    await expect(page.getByText('ConnectionStrings:LegacyCatalog')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
    await expect(catalogStatus(page)).toHaveText('The catalog could not be shown.')
    await expectCheckedState(page)
  })

  test('incompatible: rendered from a real 503 body', async ({ page }) => {
    // Signed in through this context, so the API answers with the catalog state, not 401.
    const absent = await realProblem(
      page.request,
      new URL(catalogListPath, server('absent')).href,
      503,
    )
    expect(absent['catalogState']).toBe('absent')
    await page.route(listRequest, (route) =>
      route.fulfill({
        status: 503,
        contentType: 'application/problem+json',
        body: JSON.stringify({ ...absent, catalogState: 'incompatible' }),
      }),
    )

    await page.goto(new URL('/catalog', server('absent')).href)

    await expect(page.getByRole('heading', { level: 2 })).toHaveText('Legacy Catalog Not Verified')
    await expect(page.getByText(`Trace ID: ${String(absent['traceId'])}`)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
    await expectCheckedState(page)
  })
})

// One describe per server: a signed-in storage state is never used against another server.
test.describe('not-ready catalog state', () => {
  test.use({ catalogServer: 'not_ready' })

  test('not_ready: explains that the import has not completed', async ({ page }) => {
    await page.goto(new URL('/catalog', server('not_ready')).href)

    await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Import Not Complete')
    await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
    await expectCheckedState(page)
  })
})

test.describe('connected catalog states', () => {
  test.use({ catalogServer: 'available' })

  test('list: renders the first page with pagination', async ({ page }) => {
    await page.goto(new URL('/catalog', server('available')).href)

    await expect(catalogStatus(page)).toHaveText('Showing 20 cards on page 1.')
    const results = page.getByRole('region', { name: 'Catalog results' })
    await expect(results.getByRole('listitem')).toHaveCount(20)
    await expect(results.getByRole('link', { name: 'Next Page' })).toBeVisible()
    await expect(page.getByText('Cross Source Sentinel')).toHaveCount(0)
    await expectCheckedState(page)
  })

  test('empty search: says nothing matched and offers a way back', async ({ page }) => {
    await page.goto(new URL('/catalog?q=no-such-card-zz', server('available')).href)

    await expect(page.getByRole('heading', { level: 2 })).toHaveText('No Cards Found')
    await expect(catalogStatus(page)).toHaveText('No cards found.')
    await expect(page.getByRole('link', { name: 'Start Over' })).toBeVisible()
    await expectCheckedState(page)
  })

  test('detail: renders the card and its featured print', async ({ page }) => {
    await page.goto(new URL(`/catalog/cards/${alphaCardId}`, server('available')).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')
    await expect(catalogStatus(page)).toHaveText('Showing Alpha Card.')
    await expect(page.getByRole('heading', { name: 'Featured Print' })).toBeVisible()
    await expect(page.getByRole('img', { name: 'Alpha Card, Test Set printing' })).toBeVisible()
    await expectCheckedState(page)
  })

  test('retryable error: keyboard retry replaces the error with results', async ({ page }) => {
    // A real problem body from this server, turned into a transient server failure.
    const notFound = await realProblem(
      page.request,
      new URL('/app-api/nope', server('available')).href,
      404,
    )
    let failures = 0
    await page.route(listRequest, (route) => {
      if (failures > 0) {
        return route.fallback()
      }
      failures += 1
      return route.fulfill({
        status: 500,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          ...notFound,
          status: 500,
          title: 'An error occurred while processing your request.',
          type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
        }),
      })
    })

    await page.goto(new URL('/catalog', server('available')).href)

    await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Request Failed')
    const retry = page.getByRole('button', { name: 'Retry' })
    await expect(retry).toBeVisible()
    await expectCheckedState(page)

    // Keyboard only: from the search field, past the Search button, to Retry.
    await page.getByRole('searchbox', { name: 'Search card names' }).focus()
    await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Search' })).toBeFocused()
    await page.keyboard.press('Tab')
    await expectVisibleFocus(retry)
    await page.keyboard.press('Enter')

    await expect(catalogStatus(page)).toHaveText('Showing 20 cards on page 1.')
    await expect(page.getByRole('heading', { name: 'Catalog Request Failed' })).toHaveCount(0)
    // Retry was replaced by the results; focus stays in the results region, not the page body.
    await expect(page.getByRole('region', { name: 'Catalog results' })).toBeFocused()
    expect(failures).toBe(1)
  })

  test('loading: announces progress while the list request is in flight', async ({ page }) => {
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    await page.route(listRequest, async (route) => {
      await released
      await route.fallback()
    })

    try {
      await page.goto(new URL('/catalog', server('available')).href)

      await expect(catalogStatus(page)).toHaveText('Loading catalog…')
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Catalog')
      await expectCheckedState(page)
    } finally {
      release()
    }
    await expect(catalogStatus(page)).toHaveText('Showing 20 cards on page 1.')
  })

  test('detail not found: an unknown card id explains and links back', async ({ page }) => {
    await page.goto(new URL(`/catalog/cards/${unknownCardId}`, server('available')).href)

    await expect(page.getByRole('heading', { level: 2 })).toHaveText('Card Not Found')
    await expect(catalogStatus(page)).toHaveText('The card could not be shown.')
    await expect(page.getByRole('link', { name: 'Return To Catalog' })).toBeVisible()
    await expectCheckedState(page)
  })
})
