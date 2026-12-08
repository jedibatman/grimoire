import type { Page } from '@playwright/test'

import {
  alphaCardId,
  boltCardId,
  boltFeaturedPrintId,
  catalogListPath,
  catalogStatus,
  expect,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectVisibleFocus,
  fireIceCardId,
  lostEtchingCardId,
  measureFocusRing,
  minimumFocusContrast,
  server,
  test,
} from './support/fixtures'

// Read-only journeys over the shared catalog read fixture on the `available` server: search,
// paging, filters, Oracle and print detail, and the return to the exact list URL.

interface FocusStop {
  name: string
  /** A ring is drawn and has at least 3:1 contrast with what it sits on. */
  visibleFocus: boolean
  ring: string
  onScreen: boolean
  /** Some of the element is hidden behind the sticky header (WCAG 2.4.11 asks for none hidden entirely; this asks for none at all). */
  underHeader: boolean
  /** Some of the element is hidden behind the phone's bottom bar. */
  underBar: boolean
}

/** Describes the focused element, or returns null once focus has left the document. */
async function focusStop(page: Page): Promise<FocusStop | null> {
  const inDocument = await page.evaluate(
    () => document.activeElement instanceof HTMLElement && document.activeElement !== document.body,
  )
  if (!inDocument) {
    return null
  }
  const focused = page.locator(':focus')
  const ring = await measureFocusRing(focused)
  const placement = await focused.evaluate((element) => {
    const rect = element.getBoundingClientRect()
    // Approximate the accessible name: aria-label, else text without aria-hidden parts.
    const visibleText = () => {
      const copy = element.cloneNode(true) as HTMLElement
      copy.querySelectorAll('[aria-hidden="true"]').forEach((hidden) => hidden.remove())
      return copy.textContent?.replace(/\s+/g, ' ').trim()
    }
    const label =
      element.getAttribute('aria-label') ??
      (element instanceof HTMLInputElement ? `input#${element.id || element.value}` : visibleText())
    // The header covers what scrolls under it only while it is sticky; the skip link is fixed
    // above it and never scrolls.
    const header = document.querySelector('.site-header')
    const headerStyle = header ? getComputedStyle(header) : null
    const covers =
      header !== null &&
      !header.contains(element) &&
      (headerStyle?.position === 'sticky' || headerStyle?.position === 'fixed') &&
      getComputedStyle(element).position !== 'fixed'
    const headerBottom = covers ? header.getBoundingClientRect().bottom : 0
    // On a phone the primary links are a bar fixed to the bottom, which covers what scrolls under
    // it. Its own links and the notice stack, fixed above it, are not under it.
    const bar = document.querySelector('nav[aria-label="Primary Navigation"]')
    const barTop =
      bar !== null &&
      getComputedStyle(bar).position === 'fixed' &&
      !bar.contains(element) &&
      element.closest('[data-testid="notice-stack"]') === null
        ? bar.getBoundingClientRect().top
        : null
    return {
      name: `${element.tagName.toLowerCase()}:${label ?? ''}`,
      onScreen:
        rect.width > 0 &&
        rect.height > 0 &&
        rect.bottom > 0 &&
        rect.right > 0 &&
        rect.top < window.innerHeight &&
        rect.left < window.innerWidth,
      underHeader: covers && rect.top < headerBottom - 0.5,
      underBar: barTop !== null && rect.bottom > barTop + 0.5,
    }
  })
  return {
    ...placement,
    visibleFocus: ring.focusVisible && ring.drawnBy !== null && ring.contrast >= minimumFocusContrast,
    ring: JSON.stringify(ring),
  }
}

/**
 * Tabs (or Shift+Tabs) until focus leaves the page or comes back to the first stop. When focus
 * reaches the closed Account button, Enter opens the account menu, so the traversal also visits
 * its items; focus leaving the menu closes it again.
 */
async function traverse(page: Page, key: 'Tab' | 'Shift+Tab', limit = 120): Promise<{ stops: FocusStop[]; leftDocument: boolean }> {
  const stops: FocusStop[] = []
  for (let presses = 0; presses < limit; presses += 1) {
    await page.keyboard.press(key)
    const stop = await focusStop(page)
    if (stop === null || (stops.length > 0 && stop.name === stops[0]?.name)) {
      return { stops, leftDocument: true }
    }
    stops.push(stop)
    if (stop.name === 'button:Account' && (await page.locator(':focus').getAttribute('aria-expanded')) === 'false') {
      await page.keyboard.press('Enter')
      await expect(page.locator(':focus')).toHaveAttribute('aria-expanded', 'true')
    }
  }
  return { stops, leftDocument: false }
}

/** Print-family anchors in the shared catalog read fixture. */
const tamiyosJournalCardId = '20591a83-7138-4876-b088-035bd3788be3'
/** Shadows over Innistrad #265†a, a variation of #265. */
const tamiyosJournalVariationId = '45242fd6-6e36-468c-b9ef-140fc969d343'
/** Lightning Bolt, 30th Anniversary Edition #157: a memorabilia (special) print. */
const boltMemorabiliaPrintId = '54be73dd-cb3b-411b-8f48-d12ca5183dee'

const listUrl = (query = '') => new URL(`/catalog/mtg/cards${query}`, server('available')).href

function search(page: Page) {
  return new URL(page.url()).search
}

test.describe('catalog journeys', () => {
  test.use({ catalogServer: 'available' })

  test('keyboard traversal keeps focus visible and on screen, has no trap, and Enter opens a detail', async ({
    page,
  }) => {
    await page.goto(listUrl())
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)

    const { stops, leftDocument } = await traverse(page, 'Tab')

    expect(leftDocument, 'Tab never left the page: keyboard trap').toBe(true)
    for (const stop of stops) {
      expect(stop.visibleFocus, `no visible focus on ${stop.name}: ${stop.ring}`).toBe(true)
      expect(stop.onScreen, `${stop.name} focused off screen`).toBe(true)
      expect(stop.underHeader, `${stop.name} focused under the sticky header`).toBe(false)
      expect(stop.underBar, `${stop.name} focused under the bottom bar`).toBe(false)
    }

    // Logical order: skip link, brand, primary links, the account menu and its items, search,
    // filters, results, pagination.
    const names = stops.map((stop) => stop.name)
    const order = [
      'a:Skip To Main Content',
      'a:Grimoire',
      'a:Collection',
      'a:Decks',
      'a:Catalog',
      'button:Account',
      'a:Glossary',
      'a:Engine Coverage',
      'a:API Docs',
      'a:Settings',
      // The theme control is one stop, on its checked radio.
      'input:input#system',
      'button:Sign Out',
      'input:input#catalog-search',
      'button:Search',
      'button:Filters',
      'a:Next Page',
    ].map((name) => names.indexOf(name))
    expect(order, names.join(' → ')).not.toContain(-1)
    expect(order).toEqual([...order].sort((left, right) => left - right))

    // Tab from Filters reaches the first result; Enter opens it with focus on its heading.
    await page.getByRole('button', { name: 'Filters' }).focus()
    await page.keyboard.press('Tab')
    const firstResult = page.getByRole('region', { name: 'Catalog results' }).getByRole('listitem').first().getByRole('link')
    await expect(firstResult).toBeFocused()
    const cardName = (await firstResult.textContent())?.trim() ?? ''
    await page.keyboard.press('Enter')

    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\/[0-9a-f-]{36}$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(cardName)
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
  })

  test('where the sticky header wraps, a control focused from under it scrolls clear of it', async ({ page }) => {
    // The header's height is only known at run time: it wraps onto more lines when its content
    // does not fit one row. A member's header (brand, three primary links, Account) fits one row
    // at every width above the phone layout at the default text size, so the test doubles the
    // root font size, as a reader who needs larger text does: the row no longer fits 640 pixels.
    await page.setViewportSize({ width: 640, height: 600 })
    await page.goto(listUrl())
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
    await page.evaluate(() => {
      document.documentElement.style.fontSize = '200%'
    })
    const header = page.locator('.site-header')
    await expect(header).toHaveCSS('position', 'sticky')
    const headerHeight = await header.evaluate((element) => element.getBoundingClientRect().height)
    // Taller than one row: the header's minimum height, 5rem, plus the 1rem allowance a
    // stylesheet alone would give it, at the doubled size.
    const rem = await page.evaluate(() => Number.parseFloat(getComputedStyle(document.documentElement).fontSize))
    expect(rem).toBe(32)
    expect(headerHeight).toBeGreaterThan(6 * rem)
    // The shell has measured the wrapped header into the property the scroll padding reads.
    await expect
      .poll(() => page.evaluate(() => document.documentElement.style.getPropertyValue('--header-block-size')))
      .toBe(`${String(Math.ceil(headerHeight))}px`)

    const results = page.getByRole('region', { name: 'Catalog results' })
    const cards = results.getByRole('listitem')
    const cases = [
      // The collection's add-context radio group sits right before the search form.
      {
        from: page.getByRole('group', { name: 'Add context' }).getByRole('radio', { name: 'Single-card add' }),
        to: page.getByRole('searchbox', { name: 'Search card names' }),
        key: 'Tab',
      },
      { from: cards.nth(3).getByRole('link'), to: cards.nth(4).getByRole('link'), key: 'Tab' },
      { from: cards.nth(9).getByRole('link'), to: cards.nth(8).getByRole('link'), key: 'Shift+Tab' },
    ] as const
    for (const { from, to, key } of cases) {
      // Focus the neighbor without scrolling, then park the element that takes focus just inside the header's
      // lower edge: below the old fixed allowance, still behind the header.
      await from.evaluate((element) => {
        ;(element as HTMLElement).focus({ preventScroll: true })
      })
      await to.evaluate((element, height) => {
        window.scrollBy(0, element.getBoundingClientRect().top - (height - 12))
      }, headerHeight)
      await page.keyboard.press(key)
      await expect(to).toBeFocused()
      const stop = await focusStop(page)
      expect(stop?.visibleFocus, `no visible focus on ${stop?.name ?? ''}: ${stop?.ring ?? ''}`).toBe(true)
      expect(stop?.underHeader, `${stop?.name ?? ''} focused under the sticky header`).toBe(false)
      expect(stop?.underBar, `${stop?.name ?? ''} focused under the bottom bar`).toBe(false)
    }
  })

  test('search submits to history, paging moves focus to the results heading, and refresh rebuilds both', async ({
    page,
  }) => {
    await page.goto(listUrl())
    await page.getByRole('searchbox', { name: 'Search card names' }).fill('paged')
    await page.getByRole('button', { name: 'Search' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=paged$/u)
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards for “paged” on page 1\.$/u)
    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Results For “paged”')

    await page.getByRole('link', { name: 'Next Page' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=paged&page=2$/u)
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards? for “paged” on page 2\.$/u)
    await expectVisibleFocus(page.getByRole('heading', { level: 2, name: 'Results For “paged”' }))

    await page.reload()
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards? for “paged” on page 2\.$/u)
    await expect(page.getByRole('searchbox', { name: 'Search card names' })).toHaveValue('paged')
    await expect(page.getByRole('link', { name: 'Previous Page' })).toBeVisible()

    // Back walks the pushed entries: page 1 of the search, then the browse list.
    await page.goBack()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=paged$/u)
    await page.goBack()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards$/u)
    await expectNoHorizontalOverflow(page)
    await expectNoClientSecrets(page, 'signed-in')
  })

  test('typing replaces the address after a pause without adding history', async ({ page }) => {
    await page.goto(listUrl())
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
    const historyLength = await page.evaluate(() => window.history.length)

    await page.getByRole('searchbox', { name: 'Search card names' }).pressSequentially('alpha', { delay: 40 })
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=alpha$/u)
    await expect(page.getByRole('link', { name: 'Alpha Card' }).first()).toBeVisible()
    await expect(page.getByRole('searchbox', { name: 'Search card names' })).toBeFocused()
    expect(await page.evaluate(() => window.history.length)).toBe(historyLength)
  })

  test('the filters dialog applies filters, closes with Escape, and returns focus; chips remove them', async ({
    page,
  }) => {
    const searches: URL[] = []
    page.on('request', (request) => {
      const url = new URL(request.url())
      if (url.pathname === catalogListPath) {
        searches.push(url)
      }
    })
    await page.goto(listUrl())
    await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
    const results = page.getByRole('region', { name: 'Catalog results' })
    const browseStatus = await catalogStatus(page).textContent()
    const browseFirst = await results.getByRole('listitem').first().getByRole('link').textContent()

    const filters = page.getByRole('button', { name: 'Filters' })
    await filters.focus()
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: 'Filters' })
    await expect(dialog).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
    await expectVisibleFocus(filters)

    await page.keyboard.press('Enter')
    await expect(dialog).toBeVisible()
    // Only sets with set metadata are offered, so the fixture's metadata-less
    // TST set is never an option; Preview Horizons is.
    await dialog.getByRole('searchbox', { name: 'Search sets' }).fill('preview')
    const before = searches.length
    await dialog.getByRole('checkbox', { name: /Preview Horizons/u }).check()
    await dialog.getByRole('button', { name: 'Red' }).click()
    await dialog.getByRole('button', { name: 'Red' }).click()
    await expect(dialog.getByRole('button', { name: 'Red' })).toHaveAttribute('aria-pressed', 'false')
    await expect(page).toHaveURL(/\?sets\[\]=PVW$/u)
    await dialog.getByRole('button', { name: 'Done' }).click()
    await expect(dialog).toBeHidden()
    await expectVisibleFocus(page.getByRole('button', { name: 'Filters, 1 active' }))

    await expect(page.getByRole('link', { name: 'Horizon Herald' }).first()).toBeVisible()
    // Three toggles in a burst fetched once.
    await expect.poll(() => searches.length - before).toBe(1)
    expect(searches.at(-1)?.searchParams.getAll('sets[]')).toEqual(['PVW'])
    expect(searches.at(-1)?.searchParams.getAll('colors[]')).toEqual([])

    const chips = page.getByRole('group', { name: 'Active filters' })
    await expect(chips.getByRole('link', { name: 'Remove filter: Preview Horizons' })).toBeVisible()
    await chips.getByRole('link', { name: 'Clear filters' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards$/u)
    await expect(page.getByRole('group', { name: 'Active filters' })).toHaveCount(0)

    // An offered type and a color together: the address, the chips, and the settled results
    // request carry both, and every result is a red instant. Clearing returns the browse results.
    // A slow gap between the two toggles can outlast the filter debounce and fetch the
    // Instant-only results first, so wait for the response that carries both filters.
    await filters.click()
    await expect(dialog).toBeVisible()
    await dialog.getByRole('searchbox', { name: 'Search card types' }).fill('inst')
    const typed = page.waitForResponse((response) => {
      const url = new URL(response.url())
      return (
        url.pathname === catalogListPath &&
        url.searchParams.getAll('types[]').join() === 'instant' &&
        url.searchParams.getAll('colors[]').join() === 'R'
      )
    })
    await dialog.getByRole('checkbox', { name: 'Instant', exact: true }).check()
    await dialog.getByRole('button', { name: 'Red' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?colors\[\]=R&types\[\]=instant$/u)
    await dialog.getByRole('button', { name: 'Done' }).click()
    await expect(dialog).toBeHidden()

    await expect(chips.getByRole('link', { name: 'Remove filter: Instant' })).toBeVisible()
    await expect(chips.getByRole('link', { name: 'Remove filter: Red' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Filters, 2 active' })).toBeVisible()
    type TypedCard = {
      name: string
      type_line: string | null
      color_identity: string[]
      card_faces: { type_line: string | null }[]
    }
    const typedCards = ((await (await typed).json()) as { data: TypedCard[] }).data
    expect(typedCards.length).toBeGreaterThan(0)
    for (const found of typedCards) {
      // The type filter matches the concept's full type line, which spans every face; the
      // summary's own type_line is the front face's, so an adventure or split card can match
      // through a later face (Bonecrusher Giant // Stomp).
      const fullTypeLine = [found.type_line, ...found.card_faces.map((face) => face.type_line)].join(' // ')
      expect(fullTypeLine, found.name).toMatch(/\bInstant\b/u)
      expect(found.color_identity, found.name).toContain('R')
    }
    await expect(results.getByRole('listitem').first().getByRole('link')).toHaveText(typedCards[0]?.name ?? '')
    await expect(catalogStatus(page)).toHaveText(new RegExp(`^Showing ${String(typedCards.length)} cards? on page 1\\.$`, 'u'))
    expect(searches.at(-1)?.searchParams.getAll('types[]')).toEqual(['instant'])
    expect(searches.at(-1)?.searchParams.getAll('colors[]')).toEqual(['R'])

    await chips.getByRole('link', { name: 'Clear filters' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards$/u)
    await expect(page.getByRole('group', { name: 'Active filters' })).toHaveCount(0)
    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Browse Cards')
    await expect(catalogStatus(page)).toHaveText(browseStatus ?? '')
    await expect(results.getByRole('listitem').first().getByRole('link')).toHaveText(browseFirst ?? '')
    await expectNoClientSecrets(page, 'signed-in')
  })

  test('a filtered search opens the matching print, carries its context, and returns to the exact list', async ({
    page,
  }) => {
    const list = '?q=bolt&sets[]=STA'
    await page.goto(listUrl(list))
    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Results For “bolt”')
    const result = page.getByRole('link', { name: 'Lightning Bolt', exact: true })
    await expect(result).toHaveAttribute('href', `/catalog/mtg/cards/${boltCardId}${list}`)
    await result.click()

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
    const prints = page.getByRole('region', { name: 'Prints' })
    const shown = prints.locator('a[aria-current="true"]')
    await expect(shown).toHaveCount(1)
    await expect(shown).toHaveAccessibleName(/^Strixhaven Mystical Archive/u)
    await expect(page.getByRole('heading', { level: 2, name: 'Legality' })).toBeVisible()
    await expectNoClientSecrets(page, 'signed-in')

    // Another print of the same card keeps the search context.
    const other = prints.getByRole('link').filter({ hasNotText: 'Strixhaven Mystical Archive' }).first()
    await other.click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/prints\/[0-9a-f-]{36}\?q=bolt&sets\[\]=STA$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')
    await expect(page.getByText(/^(Released|Preview) • /u)).toBeVisible()

    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')

    await page.getByRole('link', { name: 'Back To Search' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?q=bolt&sets\[\]=STA$/u)
    expect(search(page)).toBe(list)
    await expect(page.getByRole('heading', { level: 1, name: 'MTG Catalog' })).toBeFocused()
  })

  test('a glossary keyword link shows keyword chips, keeps them through a result, and clears them', async ({ page }) => {
    // The mechanic glossary links here with the catalog's keyword names; letter case is ignored.
    const list = '?keywords[]=Islandwalk&keywords[]=persist'
    const searched = page.waitForResponse((response) => {
      const url = new URL(response.url())
      return url.pathname === catalogListPath && url.searchParams.getAll('keywords[]').length === 2
    })
    await page.goto(listUrl(list))
    const cards = ((await (await searched).json()) as { data: { id: string; name: string; keywords: string[] }[] }).data
    expect(cards.length).toBeGreaterThan(0)
    for (const found of cards) {
      expect(found.keywords.map((keyword) => keyword.toLowerCase()), found.name).toEqual(
        expect.arrayContaining([expect.stringMatching(/^(islandwalk|persist)$/u)]),
      )
    }

    const chips = page.getByRole('group', { name: 'Active filters' })
    await expect(chips.getByRole('link', { name: 'Remove filter: Keyword: Islandwalk' })).toBeVisible()
    await expect(chips.getByRole('link', { name: 'Remove filter: Keyword: persist' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Filters, 2 active' })).toBeVisible()

    const first = cards[0]
    const result = page.getByRole('region', { name: 'Catalog results' }).getByRole('link', { name: first?.name ?? '', exact: true })
    await expect(result).toHaveAttribute('href', `/catalog/mtg/cards/${first?.id ?? ''}${list}`)
    await result.click()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(first?.name ?? '')

    await page.getByRole('link', { name: 'Back To Search' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards\?keywords\[\]=Islandwalk&keywords\[\]=persist$/u)
    await expect(chips.getByRole('link', { name: 'Remove filter: Keyword: Islandwalk' })).toBeVisible()
    await expect(chips.getByRole('link', { name: 'Remove filter: Keyword: persist' })).toBeVisible()

    await chips.getByRole('link', { name: 'Clear filters' }).click()
    await expect(page).toHaveURL(/\/catalog\/mtg\/cards$/u)
    await expect(page.getByRole('group', { name: 'Active filters' })).toHaveCount(0)
    await expectNoClientSecrets(page, 'signed-in')
  })

  test('a variation and a special print open from the Oracle detail as the featured print', async ({ page }) => {
    // Tamiyo's Journal: Shadows over Innistrad #265 with variations †a to †e nested under it.
    await page.goto(new URL(`/catalog/mtg/cards/${tamiyosJournalCardId}?q=journal`, server('available')).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText("Tamiyo's Journal")
    await expect(catalogStatus(page)).toHaveText("Showing Tamiyo's Journal.")
    let prints = page.getByRole('region', { name: 'Prints' })
    const variations = prints.getByRole('list', { name: 'Variations of Shadows over Innistrad', exact: true })
    await variations.getByRole('link', { name: 'Shadows over Innistrad #265†a, SOI, Variant', exact: true }).click()

    await expect(page).toHaveURL(new RegExp(`/catalog/mtg/prints/${tamiyosJournalVariationId}\\?q=journal$`, 'u'))
    await expect(catalogStatus(page)).toHaveText("Showing Tamiyo's Journal, Shadows over Innistrad.")
    let shown = prints.locator('a[aria-current="true"]')
    await expect(shown).toHaveCount(1)
    await expect(shown).toHaveAccessibleName('Shadows over Innistrad #265†a, SOI, Variant, Shown')
    await expect(shown).toHaveAttribute('href', `/catalog/mtg/prints/${tamiyosJournalVariationId}?q=journal`)

    // Lightning Bolt: its memorabilia prints sit in a separate group, collapsed by default.
    await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}?q=bolt`, server('available')).href)
    await expect(catalogStatus(page)).toHaveText('Showing Lightning Bolt.')
    prints = page.getByRole('region', { name: 'Prints' })
    const special = prints.locator('details.special-prints')
    await expect(special.locator('summary')).toHaveText(/^Art and memorabilia \(\d+\)$/u)
    await expect(special).not.toHaveAttribute('open')
    const memorabilia = special.getByRole('link', { name: '30th Anniversary Edition #157, 30A', exact: true })
    await expect(memorabilia).toBeHidden()

    await special.locator('summary').click()
    await expect(special).toHaveAttribute('open')
    await memorabilia.click()

    await expect(page).toHaveURL(new RegExp(`/catalog/mtg/prints/${boltMemorabiliaPrintId}\\?q=bolt$`, 'u'))
    await expect(catalogStatus(page)).toHaveText('Showing Lightning Bolt, 30th Anniversary Edition.')
    shown = prints.locator('a[aria-current="true"]')
    await expect(shown).toHaveCount(1)
    await expect(shown).toHaveAttribute('href', `/catalog/mtg/prints/${boltMemorabiliaPrintId}?q=bolt`)
    await expect(special.locator('a[aria-current="true"]')).toHaveCount(1)
  })

  test('the image dialog opens from the featured print and returns focus to it', async ({ page }) => {
    await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}`, server('available')).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lightning Bolt')

    const enlarge = page.getByRole('button', { name: 'Enlarge image of Lightning Bolt' })
    await enlarge.focus()
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
    await expect(dialog).toBeVisible()
    await expect(dialog.getByRole('img', { name: 'Lightning Bolt enlarged print image' })).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
    await expectVisibleFocus(enlarge)

    await enlarge.click()
    await dialog.getByRole('button', { name: 'Close Enlarged Image' }).click()
    await expect(dialog).toBeHidden()
    await expect(enlarge).toBeFocused()
  })

  test('a multi-face card switches faces from the face selector', async ({ page }) => {
    await page.goto(new URL(`/catalog/mtg/cards/${fireIceCardId}`, server('available')).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Fire // Ice')

    const faces = page.getByRole('group', { name: 'Card face' }).first()
    await expect(faces.getByRole('button', { name: 'Fire' })).toHaveAttribute('aria-pressed', 'true')
    await faces.getByRole('button', { name: 'Ice' }).click()
    await expect(faces.getByRole('button', { name: 'Ice' })).toHaveAttribute('aria-pressed', 'true')
    await expect(page.getByRole('heading', { level: 2, name: 'Ice' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Enlarge image of Ice' })).toBeVisible()
  })

  test('a card without images says so instead of showing a broken image', async ({ page }) => {
    await page.goto(new URL(`/catalog/mtg/cards/${lostEtchingCardId}`, server('available')).href)

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lost Etching')
    await expect(page.locator('p.no-image')).toHaveText('No image available')
    await expect(page.getByRole('button', { name: /^Enlarge image/u })).toHaveCount(0)
  })

  test('direct load and refresh of Oracle and print detail URLs', async ({ page }) => {
    const response = await page.goto(new URL(`/catalog/mtg/cards/${alphaCardId}`, server('available')).href)
    expect(response?.status()).toBe(200)
    expect(response?.headers()['content-type']).toContain('text/html')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')
    await expect(catalogStatus(page)).toHaveText('Showing Alpha Card.')
    await expect(page.getByRole('link', { name: 'Back To Search' })).toHaveAttribute('href', '/catalog/mtg/cards')

    const shown = page.getByRole('region', { name: 'Prints' }).locator('a[aria-current="true"]')
    const printHref = (await shown.getAttribute('href')) ?? ''
    expect(printHref).toMatch(/^\/catalog\/mtg\/prints\/[0-9a-f-]{36}$/u)
    await page.goto(new URL(printHref, server('available')).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alpha Card')
    await expect(catalogStatus(page)).toHaveText(/^Showing Alpha Card, .+\.$/u)

    await page.reload()
    await expect(catalogStatus(page)).toHaveText(/^Showing Alpha Card, .+\.$/u)
    await expectNoClientSecrets(page, 'signed-in')
  })
})

test.describe('catalog owned counts, seeded collection fixture owner (read only)', () => {
  test.use({ catalogServer: 'available', catalogAccount: 'collection-owner' })

  /** Records the path and query of every owned-counts request the page sends. */
  function recordOwnedCounts(page: Page): string[] {
    const requests: string[] = []
    page.on('request', (request) => {
      const url = new URL(request.url())
      if (url.pathname === '/app-api/collection/owned-counts') {
        requests.push(url.search)
      }
    })
    return requests
  }

  test('a search page and a detail page show the owner’s counts, one request each, and a held count opens the collection search', async ({
    page,
  }) => {
    // The fixture owner holds one copy of Lightning Bolt, its TLE #32 print.
    const requests = recordOwnedCounts(page)
    await page.goto(new URL('/catalog/mtg/cards?q=bolt', server('available')).href)
    const results = page.locator('.result-extras')
    const bolt = page.getByRole('listitem').filter({ has: page.getByRole('link', { name: 'Lightning Bolt', exact: true }) })
    await expect(bolt.getByRole('link', { name: 'Owned: 1, Lightning Bolt in your collection' })).toHaveText('Owned: 1')
    // Every other result with a display print says the owner holds none.
    await expect(results.filter({ hasText: 'Owned: 1' })).toHaveCount(1)
    await expect(results.filter({ hasText: 'Not Owned' })).toHaveCount((await results.count()) - 1)
    expect(requests).toHaveLength(1)

    requests.length = 0
    await page.goto(new URL(`/catalog/mtg/cards/${boltCardId}`, server('available')).href)
    const prints = page.getByRole('region', { name: 'Prints' })
    const held = prints.locator('li').filter({ has: page.locator(`a.print-row[href^="/catalog/mtg/prints/${boltFeaturedPrintId}"]`) })
    await expect(held.locator('.print-ownership .owned-count').first()).toHaveText('Owned: 1')
    await expect(prints.locator('.owned-count').filter({ hasText: 'Owned: 1' })).toHaveCount(1)
    await expect(prints.locator('.owned-count').filter({ hasText: 'Not Owned' })).toHaveCount((await prints.locator('.owned-count').count()) - 1)
    // Every count has its Add One, including the rows inside the closed art and memorabilia disclosure.
    await expect(prints.locator('.print-ownership button.button-secondary')).toHaveCount(await prints.locator('.owned-count').count())
    await expect(page.locator('.featured-panel .owned-count')).toHaveText('Owned: 1')
    expect(requests).toEqual([`?oracle_card_ids=${boltCardId}`])

    await page.locator('.featured-panel').getByRole('link', { name: 'Owned: 1, Lightning Bolt in your collection' }).click()
    await expect(page).toHaveURL(/\/cards\?q=Lightning(\+|%20)Bolt$/u)
    await expect(page.locator('.card-row-name')).toHaveText(['Lightning Bolt'])
  })
})
