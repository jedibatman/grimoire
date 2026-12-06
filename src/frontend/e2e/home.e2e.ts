import { createManualCard } from './support/collection'
import { createDeck, deckAt, deckServer, signInDeckUser } from './support/decks'
import { expect, expectAxeClean, expectNoHorizontalOverflow, test } from './support/fixtures'

// The signed-in start page. Each journey signs in a fresh user on the deck server and makes its
// own cards and decks, so nothing is shared between tests.
test.describe('signed-in home', () => {
  test('an owner with cards and decks reads the totals, opens a deck, returns by the brand, and follows Add Cards', async ({ page }) => {
    await signInDeckUser(page, 'home-owner')
    await createManualCard(page, deckServer(), 'Home Journey Card')
    const older = await createDeck(page, { name: 'Home Journey Older' })
    await createDeck(page, { name: 'Home Journey Newer' })

    await page.goto(deckAt('/'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Home')
    await expect(page.locator('.home-status')).toBeEmpty()

    const collection = page.getByRole('region', { name: 'Collection' })
    await expect(collection.locator('dt')).toHaveText(['Total Copies', 'Unique Cards', 'Collection Value'])
    // One manual entry, which has no price: the server totals the priced groups, of which there are none.
    await expect(collection.locator('dd')).toHaveText(['1', '1', '$0.00'])
    await expect(collection.getByRole('link', { name: 'Open Collection' })).toHaveAttribute('href', '/cards')

    const decks = page.getByRole('region', { name: 'Your Decks' })
    await expect(decks.getByRole('listitem')).toHaveCount(2)
    await expect(decks.getByRole('listitem').first()).toContainText(/Commander · Updated \w{3} \d{1,2}, \d{4}/u)
    await expect(decks.getByRole('link', { name: 'All Decks' })).toHaveAttribute('href', '/decks')
    await expect(page.getByRole('main').locator('.button:not(.button-secondary)')).toHaveText(['Add Cards'])
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await decks.getByRole('link', { name: 'Home Journey Older' }).click()
    await expect(page).toHaveURL(deckAt(`/decks/${older}`))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Home Journey Older')

    await page.getByRole('banner').getByRole('link', { name: 'Grimoire' }).click()
    await expect(page).toHaveURL(deckAt('/'))
    await expect(page.getByRole('heading', { level: 1, name: 'Home' })).toBeFocused()
    await expect(decks.getByRole('link', { name: 'Home Journey Newer' })).toBeVisible()

    await page.getByRole('main').getByRole('link', { name: 'Add Cards' }).click()
    await expect(page).toHaveURL(deckAt('/catalog/mtg/cards?acquisition_context=single_card'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('MTG Catalog')
  })

  test('a new owner sees both empty states and follows New Deck', async ({ page }) => {
    await signInDeckUser(page, 'home-new')

    await page.goto(deckAt('/'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Home')
    const collection = page.getByRole('region', { name: 'Collection' })
    await expect(collection.getByRole('heading', { level: 3 })).toHaveText('No Cards Yet')
    await expect(collection.getByRole('link', { name: 'Import Cards' })).toHaveAttribute('href', '/cards/import')
    await expect(collection.locator('dt')).toHaveCount(0)
    const decks = page.getByRole('region', { name: 'Your Decks' })
    await expect(decks.getByRole('heading', { level: 3 })).toHaveText('No Decks Yet')
    await expect(decks.getByRole('listitem')).toHaveCount(0)
    await expect(page.locator('.home-status')).toBeEmpty()
    await expect(page.getByRole('main').locator('.button:not(.button-secondary)')).toHaveText(['Add Cards'])
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.getByRole('main').getByRole('link', { name: 'New Deck' }).click()
    await expect(page).toHaveURL(deckAt('/decks/new'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('New Deck')
  })
})
