import type { Page } from '@playwright/test'

import { boltCardId, catalogStatus, expect, expectVisibleFocus, openAccountMenu, realProblem, server, test } from './support/fixtures'

// Rules support journeys on the `available` server, which reads the committed seed support
// manifest (only the two playtest servers read their own fixture manifest). The shared catalog
// fixture and the deck catalog supplement already hold a card of each tier, so this adds no
// fixture: `stale` has no card here, and the integration tests cover it.

const llanowarElvesId = '68954295-54e3-4303-a6bc-fc4547a4e3a3'
const atraxaId = '7e6b9b59-cd68-4e3c-827b-38833c92d6eb'
const newmoonHeraldId = 'd0000000-0000-4000-8000-000000000041'
const dawnwardPilgrimId = 'd0000000-0000-4000-8000-000000000051'

/** Each fixture card's expected tier, assessment, and not-assessed reason against the committed manifest. */
const expectedCards: readonly (readonly [string, string, string, string, string | null])[] = [
  ['Llanowar Elves', llanowarElvesId, 'covered', 'current', null],
  ['Lightning Strike', 'f34b9bc4-7bfe-47fd-ba23-4eeeb46026eb', 'covered', 'current', null],
  ['Wastes', '05d24b0c-904a-46b6-b42a-96a4d91a0dd4', 'covered', 'current', null],
  ['Lightning Bolt', boltCardId, 'verified', 'current', null],
  ['Sol Ring', '6ad8011d-3471-4369-9d68-b264cc027487', 'verified', 'current', null],
  ['Counterspell', 'cc187110-1148-4090-bbb8-e205694a39f5', 'verified', 'current', null],
  ['Command Tower', '0895c9b7-ae7d-4bb3-af17-3b75deb50a25', 'verified', 'current', null],
  ['Arcane Signet', '0bc7f093-bef0-4f1a-852c-4b75ebf54838', 'verified', 'current', null],
  ['Plains', 'bc71ebf6-2056-41f7-be35-b2e5c34afa99', 'verified', 'current', null],
  ['Island', 'b2c6aa39-2d2a-459c-a555-fb48ba993373', 'verified', 'current', null],
  ['Swamp', '56719f6a-1a6c-4c0a-8d21-18f7d7350b68', 'verified', 'current', null],
  ['Mountain', 'a3fb7228-e76b-4e96-a40e-20b5fed75685', 'verified', 'current', null],
  ['Forest', 'b34bb2dc-c1af-4d77-b0b3-a0fb342a5fc6', 'verified', 'current', null],
  ["Atraxa, Praetors' Voice", atraxaId, 'not_supported', 'current', null],
  ['Newmoon Herald', newmoonHeraldId, 'not_supported', 'not_assessed', 'not_commander_legal'],
  ['Dawnward Pilgrim', dawnwardPilgrimId, 'not_supported', 'not_assessed', 'not_in_seed'],
  ['Paged Card 01', '40000000-0000-0000-0000-000000000001', 'not_supported', 'not_assessed', 'not_in_seed'],
]

function at(path: string): string {
  return new URL(path, server('available')).href
}

function region(page: Page) {
  return page.getByRole('region', { name: 'Engine Coverage' })
}

test.describe('rules support journeys', () => {
  test.use({ catalogServer: 'available' })

  test('the fixture cards assess as their tier against the committed seed manifest', async ({ page }) => {
    const seen = []
    for (const [name, id] of expectedCards) {
      const response = await page.request.get(at(`/app-api/catalog/mtg/cards/${id}/rules-support`))
      expect(response.status(), name).toBe(200)
      const { data } = (await response.json()) as { data: { tier: string; assessment: string; not_assessed_reason: string | null } }
      seen.push([name, id, data.tier, data.assessment, data.not_assessed_reason])
    }
    expect(seen).toEqual(expectedCards)

    const atraxa = (await (await page.request.get(at(`/app-api/catalog/mtg/cards/${atraxaId}/rules-support`))).json()) as {
      data: { blockers: { key: string }[] }
    }
    expect(atraxa.data.blockers.map((blocker) => blocker.key)).toEqual(
      expect.arrayContaining(['capability:cap.deathtouch', 'capability:cap.lifelink']),
    )
  })

  test('each detail shows its badge and region', async ({ page }) => {
    await page.goto(at(`/catalog/mtg/cards/${llanowarElvesId}`))
    await expect(page.getByRole('link', { name: 'Engine: Covered' })).toHaveAttribute('href', '#rules-support')
    await expect(region(page).getByText('This card is covered: the rules engine can play it in a playtest.')).toBeVisible()
    await expect(region(page).getByRole('heading', { name: 'Blockers' })).toHaveCount(0)

    await page.goto(at(`/catalog/mtg/cards/${boltCardId}`))
    await expect(page.getByRole('link', { name: 'Engine: Verified' })).toBeVisible()
    await expect(region(page).getByText(/a hand-written check also confirms it/u)).toBeVisible()

    await page.goto(at(`/catalog/mtg/cards/${atraxaId}`))
    const badge = page.getByRole('link', { name: 'Engine: Not Supported' })
    await expect(badge).toBeVisible()
    // The region's groups are headed divs, not nested landmarks.
    const blockers = region(page).locator('div').filter({ has: page.getByRole('heading', { level: 3, name: 'Blockers' }) }).last()
    await expect(blockers.getByText('Deathtouch (Rule 702.2)')).toBeVisible()
    await expect(blockers.getByText('Lifelink (Rule 702.15)')).toBeVisible()
    const span = page.locator('#rules-support-face-0-reason-3')
    await expect(span).toContainText('Text the parser does not understand yet')
    await expect(span.locator('q')).toHaveText('At the beginning of your end step, proliferate.')
    await expect(page.locator('#rules-support-face-0-reason-1')).toContainText('Deathtouch')

    // The badge moves focus to the region without a route change.
    const url = page.url()
    await badge.focus()
    await page.keyboard.press('Enter')
    await expectVisibleFocus(region(page))
    expect(page.url()).toBe(url)

    await page.goto(at(`/catalog/mtg/cards/${dawnwardPilgrimId}`))
    await expect(page.getByRole('link', { name: 'Engine: Not Supported' })).toBeVisible()
    await expect(region(page).getByText(/the rules support manifest has no entry for it yet/u)).toBeVisible()
    await expect(region(page).getByRole('heading', { level: 3 })).toHaveCount(0)

    await page.goto(at(`/catalog/mtg/cards/${newmoonHeraldId}`))
    await expect(region(page).getByText(/it is not legal in Commander/u)).toBeVisible()
  })

  test('open Engine Coverage from the account menu, a format, a status, and a blocker; refresh; open a card; go back', async ({
    page,
  }) => {
    await page.goto(at('/'))
    await (await openAccountMenu(page)).getByRole('link', { name: 'Engine Coverage' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Engine Coverage' })).toBeVisible()
    await expect(page.getByRole('article')).toHaveCount(13)

    const commander = page.getByRole('article', { name: 'Commander' })
    await commander.getByRole('link', { name: 'Commander', exact: true }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/rules-support\/commander$/u)
    await expect(page.getByRole('heading', { level: 1, name: 'Commander Engine Coverage' })).toBeVisible()

    const statuses = page.getByRole('navigation', { name: 'Card status' })
    await statuses.getByRole('link', { name: /^Covered/u }).click()
    await expect(page).toHaveURL(/\?status=covered$/u)
    const covered = page.getByRole('region', { name: 'Covered Cards' })
    await expect(covered.getByRole('listitem').filter({ hasText: 'Lightning Bolt' })).toContainText('Verified')
    await expect(covered.getByRole('listitem').filter({ hasText: 'Llanowar Elves' })).not.toContainText('Verified')

    await statuses.getByRole('link', { name: /^Not supported/u }).click()
    await expect(page).toHaveURL(/\/commander$/u)
    await page.getByRole('region', { name: 'Missing Capabilities' }).getByRole('link', { name: 'Lifelink' }).click()
    await expect(page).toHaveURL(/\/commander\?blocker=capability(:|%3A)cap\.lifelink$/u)
    const list = page.getByRole('region', { name: 'Not Supported Cards' })
    await expect(list.getByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeVisible()
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards? on page 1\.$/u)
    const filteredUrl = page.url()

    await page.reload()
    await expect(page.getByRole('group', { name: 'Active filter' })).toContainText('Blocker: Lifelink')
    await expect(list.getByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeVisible()
    expect(page.url()).toBe(filteredUrl)

    await list.getByRole('link', { name: "Atraxa, Praetors' Voice" }).click()
    await expect(page.getByRole('heading', { level: 1, name: "Atraxa, Praetors' Voice" })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Engine: Not Supported' })).toBeVisible()

    await page.goBack()
    expect(page.url()).toBe(filteredUrl)
    await expect(list.getByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeVisible()
  })

  test('a failed snapshot build retries from the keyboard, then shows the counts', async ({ page }) => {
    const notFound = await realProblem(page.request, at('/app-api/nope'), 404)
    const failed = JSON.stringify({
      ...notFound,
      status: 503,
      title: 'Rules support is unavailable.',
      type: 'urn:grimoire:problem:rules-support-unavailable',
      reason: 'snapshot_failed',
    })
    // The first overview read fails as a failed snapshot build; every later read reaches the server.
    let failures = 0
    await page.route(
      (url) => url.pathname === '/app-api/catalog/mtg/rules-support/formats',
      async (route) => {
        if (failures === 0) {
          failures += 1
          await route.fulfill({ status: 503, contentType: 'application/problem+json', body: failed })
          return
        }
        await route.continue()
      },
    )

    await page.goto(at('/catalog/mtg/rules-support'))
    await expect(page.getByRole('heading', { level: 2, name: 'Counts Not Prepared' })).toBeVisible()
    const retry = page.getByRole('button', { name: 'Try Again' })
    await retry.focus()
    await page.keyboard.press('Enter')

    const commander = page.getByRole('article', { name: 'Commander' })
    await expect(commander).toBeVisible()
    await expect(commander.getByText(/\d%/u).first()).toBeVisible()
    await expect(page.getByRole('heading', { level: 2, name: 'Counts Not Prepared' })).toHaveCount(0)
    expect(failures).toBe(1)
  })

  test('paging moves focus to the list heading, a reload keeps the page, and a format list opens a card legal nowhere in Commander', async ({
    page,
  }) => {
    await page.goto(at('/catalog/mtg/rules-support/commander'))
    await page.getByRole('navigation', { name: 'Card list pages' }).getByRole('link', { name: 'Next Page' }).click()
    await expect(page).toHaveURL(/\/commander\?page=2$/u)
    const listHeading = page.getByRole('heading', { level: 2, name: 'Not Supported Cards' })
    await expectVisibleFocus(listHeading)
    const pageTwo = page.getByRole('region', { name: 'Not Supported Cards' })
    await expect(pageTwo.getByText(/· Page 2 of \d+/u)).toBeVisible()
    const cardsOnPageTwo = await pageTwo.locator('ol.card-list > li > a').allTextContents()
    expect(cardsOnPageTwo.length).toBeGreaterThan(0)

    // The page lives in the address, so a reload shows the same page of the same list.
    await page.reload()
    await expect(page).toHaveURL(/\/commander\?page=2$/u)
    await expect(listHeading).toBeVisible()
    await expect(pageTwo.getByText(/· Page 2 of \d+/u)).toBeVisible()
    await expect(pageTwo.locator('ol.card-list > li > a')).toHaveText(cardsOnPageTwo)
    const pages = page.getByRole('navigation', { name: 'Card list pages' })
    await expect(pages.getByText('Page 2', { exact: true })).toHaveAttribute('aria-current', 'page')
    await expect(pages.getByRole('link', { name: 'Previous Page' })).toHaveAttribute('href', '/catalog/mtg/rules-support/commander')

    await page.goto(at('/catalog/mtg/rules-support/vintage?status=not_assessed'))
    const list = page.getByRole('region', { name: 'Not Assessed Cards' })
    await list.getByRole('link', { name: 'Black Lotus' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Black Lotus' })).toBeVisible()
    await expect(region(page).getByText(/it is not legal in Commander/u)).toBeVisible()
  })
})
