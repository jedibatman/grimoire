import type { Page } from '@playwright/test'

import {
  alphaCardId,
  boltCardId,
  catalogApiPrefix,
  catalogListPath,
  catalogStatus,
  datedCardDetail,
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectVisibleFocus,
  heraldCardId,
  realProblem,
  server,
  test,
} from './support/fixtures'

const listRequest = (url: URL) => url.pathname === catalogListPath
const unknownId = '2fffffff-ffff-4fff-8fff-ffffffffffff'

async function expectCheckedState(page: Page): Promise<void> {
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
  await expectNoClientSecrets(page, 'signed-in')
}

test.describe('unavailable catalog states', () => {
  test.use({ catalogServer: 'absent' })

  test('absent: a missing catalog shape row names migrate on the list and the detail', async ({ page }) => {
    const problem = await realProblem(page.request, new URL(catalogListPath, server('absent')).href, 503)
    expect(problem['catalogState']).toBe('absent')
    expect(problem['catalogReason']).toBe('catalog_shape_absent')

    await page.goto(new URL('/catalog/mtg/cards', server('absent')).href)

    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Catalog Not Set Up')
    await expect(page.getByText(/Run migrate.*pnpm reset --discard-data/u)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
    await expect(catalogStatus(page)).toHaveText('The catalog could not be shown.')
    await expect(page.getByRole('main')).not.toContainText(/probe|bootstrap/iu)
    await expectCheckedState(page)

    await page.goto(new URL(`/catalog/mtg/cards/${alphaCardId}`, server('absent')).href)
    await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Not Set Up')
    await expect(catalogStatus(page)).toHaveText('The card could not be shown.')
    await expectCheckedState(page)
  })

  // Reasons no e2e server produces: a lost privilege, and a body without a reason.
  for (const [reason, heading] of [
    [null, 'Catalog Not Readable'],
    ['catalog_privilege_denied', 'Catalog Not Readable'],
  ] as const) {
    test(`incompatible (${reason ?? 'no reason'}): rendered from a real 503 body`, async ({ page }) => {
      // Signed in through this context, so the API answers with the catalog state, not 401.
      const absent = await realProblem(page.request, new URL(catalogListPath, server('absent')).href, 503)
      expect(absent['catalogState']).toBe('absent')
      const base = { ...absent }
      delete base['catalogReason']
      await page.route(listRequest, (route) =>
        route.fulfill({
          status: 503,
          contentType: 'application/problem+json',
          body: JSON.stringify({
            ...base,
            catalogState: 'incompatible',
            ...(reason === null ? {} : { catalogReason: reason }),
          }),
        }),
      )

      await page.goto(new URL('/catalog/mtg/cards', server('absent')).href)

      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText(heading)
      await expect(page.getByText(/Run migrate.*pnpm reset --discard-data/u)).toBeVisible()
      await expect(page.getByRole('main')).not.toContainText(/bootstrap/iu)
      await expect(page.getByText(`Trace ID: ${String(absent['traceId'])}`)).toBeVisible()
      await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
      await expectCheckedState(page)
    })
  }
})

test.describe('incompatible catalog state', () => {
  test.use({ catalogServer: 'incompatible' })

  test('incompatible: a shape-version row naming another version is unavailable on the list and the detail', async ({ page }) => {
    const problem = await realProblem(page.request, new URL(catalogListPath, server('incompatible')).href, 503)
    expect(problem['catalogState']).toBe('incompatible')
    expect(problem['catalogReason']).toBe('catalog_shape_incompatible')

    await page.goto(new URL('/catalog/mtg/cards', server('incompatible')).href)
    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Catalog Shape Out Of Date')
    await expect(page.getByText(/Run migrate.*pnpm reset --discard-data/u)).toBeVisible()
    await expect(page.getByRole('main')).not.toContainText(/bootstrap/iu)
    await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
    await expect(catalogStatus(page)).toHaveText('The catalog could not be shown.')
    await expectCheckedState(page)

    await page.goto(new URL(`/catalog/mtg/cards/${alphaCardId}`, server('incompatible')).href)
    await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Shape Out Of Date')
    await expect(catalogStatus(page)).toHaveText('The card could not be shown.')
    await expectCheckedState(page)
  })
})

// One describe per server: a signed-in storage state is never used against another server.
test.describe('not-ready catalog state', { tag: '@not_ready' }, () => {
  test.use({ catalogServer: 'not_ready' })

  test('not_ready: a migrated catalog with no import names the bootstrap command', async ({ page }) => {
    const problem = await realProblem(page.request, new URL(catalogListPath, server('not_ready')).href, 503)
    expect(problem['catalogState']).toBe('not_ready')
    expect(problem['catalogReason']).toBe('catalog_import_not_ready')

    await page.goto(new URL('/catalog/mtg/cards', server('not_ready')).href)

    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Catalog Not Imported Yet')
    await expect(page.getByText(/pnpm catalog:bootstrap/u)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
    await expectCheckedState(page)
  })
})

test.describe('connected catalog states', () => {
  test.use({ catalogServer: 'available' })

  test('browse: renders the first page with results and pagination', async ({ page }) => {
    await page.goto(new URL('/catalog/mtg/cards', server('available')).href)

    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
    await expect(page.getByRole('heading', { level: 2, name: 'Browse Cards' })).toBeVisible()
    const results = page.getByRole('region', { name: 'Catalog results' })
    await expect(results.getByRole('listitem').first()).toBeVisible()
    await expect(results.getByRole('link', { name: 'Next Page' })).toBeVisible()
    await expectCheckedState(page)
  })

  test('empty search: says nothing matched and offers a way back', async ({ page }) => {
    await page.goto(new URL('/catalog/mtg/cards?q=no-such-card-zz', server('available')).href)

    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('No Cards Found')
    await expect(catalogStatus(page)).toHaveText('No cards found.')
    await expect(page.getByRole('link', { name: 'Start Over' })).toBeVisible()
    await expectCheckedState(page)
  })

  test('too long: a search over 200 code points shows the message and sends no request', async ({ page }) => {
    const searches: string[] = []
    page.on('request', (request) => {
      if (listRequest(new URL(request.url()))) {
        searches.push(request.url())
      }
    })

    await page.goto(new URL(`/catalog/mtg/cards?q=${encodeURIComponent('🜁'.repeat(201))}`, server('available')).href)

    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Search Text Too Long')
    await expect(catalogStatus(page)).toHaveText('The search text is too long.')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
    expect(searches).toEqual([])
    await expect(page.getByRole('searchbox', { name: 'Search card names' })).toHaveAttribute('maxlength', '200')
  })

  test('retryable error: keyboard retry replaces the error with results', async ({ page }) => {
    // A real problem body from this server, turned into a transient server failure.
    const notFound = await realProblem(page.request, new URL('/app-api/nope', server('available')).href, 404)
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

    await page.goto(new URL('/catalog/mtg/cards', server('available')).href)

    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Catalog Request Failed')
    const retry = page.getByRole('button', { name: 'Retry' })
    await expect(retry).toBeVisible()
    await expectCheckedState(page)

    // Keyboard only: from the search field, past Search and Filters, to Retry.
    await page.getByRole('searchbox', { name: 'Search card names' }).focus()
    await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Search' })).toBeFocused()
    await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Filters' })).toBeFocused()
    await page.keyboard.press('Tab')
    await expectVisibleFocus(retry)
    await page.keyboard.press('Enter')

    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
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
      await page.goto(new URL('/catalog/mtg/cards', server('available')).href)

      await expect(catalogStatus(page)).toHaveText('Loading catalog…')
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('MTG Catalog')
      await expectCheckedState(page)
    } finally {
      release()
    }
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
  })

  test('detail not found: unknown and malformed card ids explain and link back', async ({ page }) => {
    for (const id of [unknownId, 'not-a-card-id']) {
      await page.goto(new URL(`/catalog/mtg/cards/${id}`, server('available')).href)

      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Card Not Found')
      await expect(catalogStatus(page)).toHaveText('The card could not be shown.')
      await expect(page.getByRole('link', { name: 'Return To Catalog' })).toHaveAttribute('href', '/catalog/mtg/cards')
      await expectCheckedState(page)
    }
  })

  test('print not found: unknown and malformed print ids explain and link back', async ({ page }) => {
    for (const id of [unknownId, 'not-a-print-id']) {
      await page.goto(new URL(`/catalog/mtg/prints/${id}`, server('available')).href)

      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Print Not Found')
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Print Detail')
      await expect(catalogStatus(page)).toHaveText('The print could not be shown.')
      await expectCheckedState(page)
    }
  })

  test('release pending: a preview-only card explains itself and shows no legality', async ({ page }) => {
    await page.goto(new URL(`/catalog/mtg/cards/${heraldCardId}`, server('available')).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Horizon Herald')
    await expect(page.getByRole('heading', { level: 2, name: 'Release Pending' })).toBeVisible()
    await expect(page.getByRole('heading', { level: 2, name: 'Legality' })).toHaveCount(0)
    await expectCheckedState(page)
  })

  test('legality pending refresh: catalog data older than the first release replaces the table with a notice', async ({ page }) => {
    // The real Lightning Bolt body, as if the catalog came from a snapshot before its 1993 release.
    await datedCardDetail(page, boltCardId, '1990-01-01T00:00:00+00:00', 'Jan 1, 1990')

    await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}`, server('available')).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
    const legality = page.getByRole('region', { name: 'Legality' })
    await expect(legality.getByText(/Legality isn't shown because the catalog data, from Jan 1, 1990, may predate this card's release on .+\. A catalog refresh will update it\./u)).toBeVisible()
    await expect(legality.getByRole('table')).toHaveCount(0)
    await expectCheckedState(page)
  })

  test('dated legality: catalog data after the first release shows the table with its date', async ({ page }) => {
    await datedCardDetail(page, boltCardId, '2026-06-14T23:30:00+00:00', 'Jun 14, 2026')

    await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}`, server('available')).href)

    const legality = page.getByRole('region', { name: 'Legality' })
    await expect(legality.getByRole('table')).toBeVisible()
    await expect(legality.getByText('Catalog data as of Jun 14, 2026.')).toBeVisible()
  })

  test('undated legality: the fixture records no source time, so the table shows without a date', async ({ page }) => {
    await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}`, server('available')).href)

    const legality = page.getByRole('region', { name: 'Legality' })
    await expect(legality.getByRole('table')).toBeVisible()
    await expect(legality.getByText(/Catalog data as of|isn't shown/u)).toHaveCount(0)
  })

  test('every catalog API call the app makes stays on the browser transport', async ({ page }) => {
    const calls: string[] = []
    page.on('request', (request) => {
      const url = new URL(request.url())
      if (url.pathname.startsWith('/api/') || url.pathname.startsWith(catalogApiPrefix)) {
        calls.push(url.pathname)
        expect(request.headers()['authorization'], url.pathname).toBeUndefined()
      }
    })

    await page.goto(new URL(`/catalog/mtg/cards/${alphaCardId}`, server('available')).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')

    expect(calls.length).toBeGreaterThan(0)
    expect(calls.every((path) => path.startsWith(catalogApiPrefix))).toBe(true)
  })
})
