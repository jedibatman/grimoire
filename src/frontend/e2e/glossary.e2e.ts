import type { Page } from '@playwright/test'

import { catalogListPath, expect, openAccountMenu, server, test } from './support/fixtures'

// Mechanic glossary journeys (design Decision 13). The `playtest` server ingests the synthetic
// rules fixture tests/Fixtures/playtest/e2e-ingest/rules.txt through the real `rules-ingest`
// mode, so its glossary holds one edition with text: the keyword ability Flying (702.9) with
// placeholder subrules, a continuation line, and an example. Its catalog is the shared fixture,
// whose keyword coverage is `available` against the playtest support manifest; rows assert
// coverage labels, not counts. The `available` server has no ruleset, so its one row checks
// `no_ruleset`. Every rule body here is a synthetic placeholder.

const glossaryListPath = '/app-api/rules/mtg/mechanics'

function at(path: string, name: 'playtest' | 'available' = 'playtest'): string {
  return new URL(path, server(name)).href
}

function glossaryStatus(page: Page) {
  return page.getByTestId('glossary-status')
}

function results(page: Page) {
  return page.getByRole('region', { name: 'Glossary results' })
}

const coverageLabel = /^(?:\d[\d,]* of \d[\d,]* cards|Coverage unknown)$/u

test.describe('mechanic glossary', () => {
  test.use({ catalogServer: 'playtest' })

  test('the account menu link opens the glossary, which lists the edition with kind, rule, engine status, and coverage', async ({ page }) => {
    await page.goto(at('/'))
    await (await openAccountMenu(page)).getByRole('link', { name: 'Glossary' }).click()
    await expect(page).toHaveURL(/\/glossary$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Glossary')
    await expect(glossaryStatus(page)).toHaveText('1 mechanic.')
    await expect(page.getByText('Rules edition e2e-1, effective 2026-01-01')).toBeVisible()

    const items = results(page).getByRole('listitem')
    await expect(items).toHaveCount(1)
    const flying = items.first()
    await expect(flying.getByRole('link', { name: 'Flying' })).toHaveAttribute('href', '/glossary/flying')
    await expect(flying.getByText('Keyword ability')).toBeVisible()
    await expect(flying.getByText('702.9', { exact: true })).toBeVisible()
    await expect(flying.locator('.status-badge')).toHaveText(
      /^(?:Implemented|Partly implemented|No engine support needed|Not implemented)$/u,
    )
    await expect(flying.locator('dt', { hasText: 'Coverage' }).locator('xpath=following-sibling::dd')).toHaveText(coverageLabel)
  })

  test('search, kind, and status live in the URL, survive a refresh, and open the same in a new tab', async ({ context, page }) => {
    const listed = page.waitForResponse((response) => new URL(response.url()).pathname === glossaryListPath)
    await page.goto(at('/glossary'))
    const listBody = (await (await listed).json()) as { data: { engine_status: string }[] }
    const flyingStatus = listBody.data[0]?.engine_status ?? ''
    expect(flyingStatus).not.toBe('')
    await expect(glossaryStatus(page)).toHaveText('1 mechanic.')
    const searched = page.waitForRequest((request) => {
      const url = new URL(request.url())
      return url.pathname === glossaryListPath && url.searchParams.get('q') === 'fly'
    })
    await page.getByRole('searchbox', { name: 'Search mechanics' }).fill('fly')
    await searched
    await expect(page).toHaveURL(/\/glossary\?q=fly$/u)
    await expect(glossaryStatus(page)).toHaveText('1 mechanic matches this search.')
    await expect(results(page).getByText('Matched the name')).toBeVisible()

    // Keyword actions: the edition has none, so the empty-search state shows.
    const kind = page.getByRole('group', { name: 'Kind' })
    const filtered = page.waitForRequest((request) => {
      const url = new URL(request.url())
      return url.pathname === glossaryListPath && url.searchParams.get('kind') === 'keyword_action'
    })
    await kind.getByRole('radio', { name: 'Keyword actions' }).check()
    await filtered
    await expect(page).toHaveURL(/\/glossary\?q=fly&kind=keyword_action$/u)
    await expect(glossaryStatus(page)).toHaveText('No mechanics match this search.')
    await expect(page.getByRole('heading', { level: 2, name: 'No Mechanics Found' })).toBeVisible()

    await kind.getByRole('radio', { name: 'Keyword abilities' }).check()
    const status = page.waitForRequest((request) => {
      const url = new URL(request.url())
      return url.pathname === glossaryListPath && url.searchParams.has('engine_status') && !url.searchParams.has('status')
    })
    const select = page.getByRole('combobox', { name: 'Engine status' })
    await select.selectOption(flyingStatus)
    await status
    const shared = `/glossary?q=fly&kind=keyword_ability&status=${flyingStatus}`
    await expect.poll(() => { const url = new URL(page.url()); return url.pathname + url.search }).toBe(shared)
    await expect(glossaryStatus(page)).toHaveText('1 mechanic matches this search.')

    await page.reload()
    await expect(page.getByRole('searchbox', { name: 'Search mechanics' })).toHaveValue('fly')
    await expect(kind.getByRole('radio', { name: 'Keyword abilities' })).toBeChecked()
    await expect(select).toHaveValue(flyingStatus)
    await expect(glossaryStatus(page)).toHaveText('1 mechanic matches this search.')

    const other = await context.newPage()
    await other.goto(at(shared))
    await expect(other.getByRole('searchbox', { name: 'Search mechanics' })).toHaveValue('fly')
    await expect(other.getByRole('group', { name: 'Kind' }).getByRole('radio', { name: 'Keyword abilities' })).toBeChecked()
    await expect(other.getByRole('combobox', { name: 'Engine status' })).toHaveValue(flyingStatus)
    await expect(other.getByTestId('glossary-status')).toHaveText('1 mechanic matches this search.')
    await expect(other.getByRole('region', { name: 'Glossary results' }).getByRole('link', { name: 'Flying' })).toBeVisible()
    await other.close()
  })

  test('the detail shows the synthetic rules in order with a labelled example, engine support, coverage, and example cards', async ({ page }) => {
    await page.goto(at('/glossary'))
    await results(page).getByRole('link', { name: 'Flying' }).click()
    await expect(page).toHaveURL(/\/glossary\/flying$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Flying')
    await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1)
    await expect(page.getByRole('heading', { level: 2 })).toHaveText(['Engine Support', 'Coverage', 'Rules', 'Example Cards'])
    await expect(page.getByTestId('engine-status-explanation')).not.toBeEmpty()
    await expect(page.locator('.coverage')).toHaveText(coverageLabel)

    const rules = page.locator('.rule-list')
    await expect(rules.locator('.rule-number')).toHaveText(['702.9', '702.9a', '702.9b'])
    // innerText keeps the rendered line break, which `white-space: pre-line` must keep; a string
    // `toHaveText` would collapse it.
    expect(await rules.locator('.rule-text').nth(1).evaluate((element) => (element as HTMLElement).innerText)).toBe(
      'Placeholder text for a synthetic flying subrule.\nPlaceholder continuation line for the synthetic flying subrule.',
    )
    await expect(rules.getByText('Example', { exact: true })).toHaveCount(1)
    await expect(rules.locator('.example-text')).toHaveText('Placeholder example text for the synthetic flying subrule.')
    await expect(rules).not.toContainText('Example:')

    const cards = page.locator('.example-cards > li')
    const count = await cards.count()
    expect(count).toBeGreaterThan(0)
    expect(count).toBeLessThanOrEqual(12)
    const first = cards.first().getByRole('link')
    const name = (await first.textContent())?.trim() ?? ''
    await expect(first).toHaveAttribute('href', /^\/catalog\/mtg\/cards\/[0-9a-f-]{36}$/u)
    await first.click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\/[0-9a-f-]{36}$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(name)
  })

  test('Browse all N cards opens the catalog with the keyword chip and the same total', async ({ page }) => {
    await page.goto(at('/glossary/flying'))
    const browse = page.getByRole('link', { name: /^Browse all [\d,]+ cards in the catalog$/u })
    const total = /Browse all ([\d,]+) cards/u.exec((await browse.textContent()) ?? '')?.[1]?.replace(/,/gu, '') ?? ''
    expect(Number(total)).toBeGreaterThan(0)

    const searched = page.waitForResponse((response) => {
      const url = new URL(response.url())
      return url.pathname === catalogListPath && url.searchParams.getAll('keywords[]').includes('Flying')
    })
    await browse.click()
    const body = (await (await searched).json()) as { meta: { total_entries: number } }
    expect(body.meta.total_entries).toBe(Number(total))
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?keywords\[\]=Flying$/u)
    await expect(page.getByRole('group', { name: 'Active filters' }).getByRole('link', { name: 'Remove filter: Keyword: Flying' })).toBeVisible()
    await expect(page.locator('.results-context')).toContainText(`${Number(total).toLocaleString('en-US')} card`)
  })

  test('an unknown mechanic shows the not-found state', async ({ page }) => {
    await page.goto(at('/glossary/not-a-mechanic'))
    await expect(page.getByRole('heading', { level: 2, name: 'Mechanic Not Found' })).toBeVisible()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Glossary')
  })
})

test.describe('mechanic glossary before any rules ingest', () => {
  test.use({ catalogServer: 'available' })

  test('both routes keep their heading, show no results or rule text, and explain how the owner loads the rules', async ({ page }) => {
    await page.goto(at('/glossary', 'available'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Glossary')
    await expect(page.getByRole('heading', { level: 2, name: 'No Rules Loaded' })).toBeVisible()
    await expect(page.getByTestId('glossary-problem')).toContainText('pnpm rules:ingest --file <name>')
    await expect(page.getByRole('searchbox', { name: 'Search mechanics' })).toBeVisible()
    await expect(page.getByRole('group', { name: 'Kind' })).toBeVisible()
    await expect(page.getByRole('combobox', { name: 'Engine status' })).toBeVisible()
    await expect(page.locator('.mechanic-results')).toHaveCount(0)

    // A saved mechanic link: the 404 carries the rules state, so the same message shows.
    await page.goto(at('/glossary/flying', 'available'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Glossary')
    await expect(page.getByRole('heading', { level: 2, name: 'No Rules Loaded' })).toBeVisible()
    await expect(page.getByTestId('glossary-problem')).toContainText('pnpm rules:ingest --file <name>')
    await expect(page.locator('.rule-list')).toHaveCount(0)
  })
})
