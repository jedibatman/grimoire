import type { Locator, Page } from '@playwright/test'

import { appAnnouncer } from './support/collection'
import {
  addCards,
  canvas,
  canvasCounts,
  commandZone,
  createDeck,
  deckAt,
  deckCards,
  deckServer,
  importPanel,
  openDeck,
  readDeck,
  searchCards,
  sendDeckRequest,
  signInDeckUser,
} from './support/decks'
import {
  boltCardId,
  expect,
  expectNoClientSecrets,
  expectVisibleFocus,
  noticeStack,
  signIn,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'

// Deck journeys (design Decision 16). Each test signs in a fresh user on the `accounts` server
// and makes its own decks. The 19 non-playtest cases of the old `deck_live_test.exs` are named
// in a comment above the test that carries them ("Old: ..."); the rest are the journeys the
// design adds. Where a flash redirect was used before, the app shows a state in place
// (Decision 13), and the right-click menu became a card menu button.

test.describe.configure({ mode: 'parallel' })

const uuidPath = /\/decks\/[0-9a-f-]{36}$/u

function preview(page: Page) {
  return importPanel(page).getByTestId('import-preview')
}

function importNotice(page: Page) {
  return importPanel(page).getByTestId('import-notice')
}

/** Rewrites the body of the next manual entry save, as a forged browser request would. */
async function forgeEntryBody(page: Page, body: Record<string, unknown>): Promise<void> {
  await page.route(
    (url) => /\/app-api\/decks\/[^/]+\/entries$/u.test(url.pathname),
    async (route) => {
      if (route.request().method() !== 'PUT') {
        return route.fallback()
      }
      const sent = route.request().postDataJSON() as Record<string, unknown>
      return route.continue({ postData: JSON.stringify({ ...sent, ...body }) })
    },
    { times: 1 },
  )
}

/** Opens a card's menu in `scope` and chooses `item`. */
async function chooseCardAction(page: Page, cardName: string, item: string, scope = canvas(page)): Promise<void> {
  await scope.getByRole('button', { name: `Actions for ${cardName}` }).click()
  await page.getByRole('menu', { name: `Actions for ${cardName}` }).getByRole('menuitem', { name: item }).click()
}

/** Shift-Tabs back until `target` has focus, checking each stop's focus ring. */
async function tabBackTo(page: Page, target: Locator, limit = 30): Promise<void> {
  for (let press = 0; press < limit; press += 1) {
    await page.keyboard.press('Shift+Tab')
    await expectVisibleFocus(page.locator(':focus'))
    if (await target.evaluate((element) => element === document.activeElement)) {
      return
    }
  }
  throw new Error(`Focus did not reach the element within ${String(limit)} Shift+Tab presses.`)
}

test.describe('deck list and create', () => {
  // Old: Index "renders an empty state for a user with no decks".
  test('a user with no decks sees the empty state', async ({ page }) => {
    await signInDeckUser(page, 'empty')
    await page.goto(deckAt('/decks'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Decks')
    await expect(page.getByRole('heading', { level: 2, name: 'No Decks Yet' })).toBeVisible()
    await expect(page.locator('.decks-status')).toHaveText('You have no decks yet.')
    await expect(page.getByRole('link', { name: 'New deck' })).toBeVisible()
  })

  // Old: Index "creates a new deck and renders the deck editor shell" (field errors, then the
  // empty workspace). A select cannot send an unknown format, so the API answers that one.
  test('create a deck after field errors and land on the empty workspace', async ({ page }) => {
    await signInDeckUser(page, 'create')
    await page.goto(deckAt('/decks'))
    await page.getByRole('link', { name: 'New deck' }).click()
    await expect(page).toHaveURL(/\/decks\/new$/u)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('New Deck')

    await page.getByLabel('Notes').fill('n'.repeat(1001))
    await page.getByRole('button', { name: 'Create Deck' }).click()
    const summary = page.getByRole('group', { name: 'Deck Not Saved' })
    await expect(summary).toBeFocused()
    await expect(summary).toContainText("Name: can't be blank")
    await expect(summary).toContainText('Notes: should be at most 1000 character(s)')
    await expect(page.getByLabel('Name')).toHaveAttribute('aria-invalid', 'true')

    const forged = await sendDeckRequest(page, 'POST', '/app-api/decks', { name: 'Forged', format: 'no-such-format' })
    expect(forged.status).toBe(400)
    expect(forged.body).toMatchObject({ errors: { format: ['is invalid'] } })

    await page.getByLabel('Name').fill('Commander Brew')
    await page.getByLabel('Notes').fill('Created in the browser.')
    await page.getByRole('button', { name: 'Create Deck' }).click()
    await expect(page).toHaveURL(uuidPath)
    await expect(page.getByRole('heading', { level: 1, name: 'Commander Brew' })).toBeFocused()
    await expect(appAnnouncer(page)).toHaveText('Deck created.')
    await expect(noticeStack(page)).toContainText('Deck created.')
    await expect(page.locator('.deck-header .lede')).toHaveText('Commander deck · 0 copies')
    await expect(page.getByText('Created in the browser.')).toBeVisible()
    await expect(commandZone(page)).toContainText('No commander yet.')
    await expect(canvasCounts(page)).toHaveText('0 cards · 0 copies')
    await expect(canvas(page).getByRole('heading', { level: 3, name: 'No Cards Yet' })).toBeVisible()
    for (const name of ['Add Cards', 'Import A Deck List', 'Ownership And Value']) {
      await expect(page.getByRole('heading', { level: 2, name })).toBeVisible()
    }
  })

  // Old: Index "creates a new deck with a pasted import list".
  test('create a deck with a complete deck list', async ({ page }) => {
    await signInDeckUser(page, 'create-import')
    await page.goto(deckAt('/decks/new'))
    await page.getByLabel('Name').fill('Imported Tempo')
    await page.getByLabel('Format').selectOption('modern')
    await page.getByLabel('Notes').fill('Created with import.')
    await page.getByLabel('Deck list (optional)').fill('4 Lightning Bolt\n2 Island\n')
    await page.getByRole('button', { name: 'Create Deck' }).click()

    await expect(page).toHaveURL(uuidPath)
    await expect(page.getByRole('heading', { level: 1, name: 'Imported Tempo' })).toBeFocused()
    await expect(appAnnouncer(page)).toHaveText('Deck created.')
    await expect(noticeStack(page)).toContainText('Deck created.')
    await expect(page.locator('.deck-header .lede')).toHaveText('Modern deck · 6 copies')
    await expect(canvasCounts(page)).toHaveText('2 cards · 6 copies')
    await expect(canvas(page).getByText('Lightning Bolt', { exact: true })).toBeVisible()
    await expect(canvas(page).getByText('Island', { exact: true })).toBeVisible()
  })

  // Old: Index "blocks deck creation when the pasted create-time import has issues", then the
  // design's create-time journey: the incomplete list is corrected in place and the deck is made.
  test('an incomplete deck list blocks creation and is corrected in place', async ({ page }) => {
    await signInDeckUser(page, 'create-incomplete')
    await page.goto(deckAt('/decks/new'))
    await page.getByLabel('Name').fill('Bad Import')
    await page.getByLabel('Format').selectOption('modern')
    await page.getByLabel('Deck list (optional)').fill('1 Missing Catalog Card\n')
    await page.getByRole('button', { name: 'Create Deck' }).click()

    const incomplete = page.getByTestId('import-preview')
    await expect(incomplete.getByRole('heading', { level: 2, name: 'Import Needs Attention' })).toBeFocused()
    await expect(incomplete).toContainText('Missing Catalog Card')
    await expect(incomplete).toContainText('Nothing has been saved yet. Fix the deck list and try again.')
    await expect(appAnnouncer(page)).toHaveText('The deck was not created. The deck list needs attention.')
    await expect(page).toHaveURL(/\/decks\/new$/u)
    await expect(page.getByLabel('Name')).toHaveValue('Bad Import')
    await expect(page.getByLabel('Format')).toHaveValue('modern')
    const list = await sendDeckRequest(page, 'GET', '/app-api/decks', null)
    expect(list.body).toMatchObject({ decks: [] })

    await page.getByLabel('Deck list (optional)').fill('4 Lightning Bolt\n2 Island\n')
    await page.getByRole('button', { name: 'Create Deck' }).click()
    await expect(page).toHaveURL(uuidPath)
    await expect(page.getByRole('heading', { level: 1, name: 'Bad Import' })).toBeVisible()
    await expect(page.locator('.deck-header .lede')).toHaveText('Modern deck · 6 copies')
  })

  // Old: Index "deletes a deck from the listing".
  test('delete a deck from the list', async ({ page }) => {
    await signInDeckUser(page, 'delete')
    const alpha = await createDeck(page, { name: 'Alpha Brew' })
    await createDeck(page, { name: 'Beta Brew' })
    await page.goto(deckAt('/decks'))
    await expect(page.locator('.decks-status')).toHaveText('Showing 2 decks, most recently updated first.')

    await page.getByRole('button', { name: 'Delete Alpha Brew' }).click()
    const dialog = page.getByRole('dialog', { name: 'Delete Alpha Brew?' })
    await dialog.getByRole('button', { name: 'Confirm Delete' }).click()
    await expect(dialog).toBeHidden()
    await expect(page.getByRole('link', { name: 'Alpha Brew', exact: true })).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Beta Brew', exact: true })).toBeFocused()
    await expect(appAnnouncer(page)).toHaveText('Alpha Brew was deleted.')
    await expect(noticeStack(page)).toContainText('Alpha Brew was deleted.')
    expect((await sendDeckRequest(page, 'GET', `/app-api/decks/${alpha}`, null)).status).toBe(404)
  })
})

test.describe('deck workspace', () => {
  // Old: Show "renders editable deck sections and supports rename flow".
  test('rename a deck after a blank-name error', async ({ page }) => {
    await signInDeckUser(page, 'rename')
    const id = await createDeck(page, { name: 'Rename Me', notes: 'still here' })
    await openDeck(page, id)
    await expect(canvasCounts(page)).toHaveText('0 cards · 0 copies')
    await expect(page.getByRole('region', { name: 'Ownership And Value' })).toContainText('Required copies')

    await page.getByRole('navigation', { name: 'Deck actions' }).getByRole('link', { name: 'Edit deck' }).click()
    await expect(page).toHaveURL(new RegExp(`/decks/${id}/edit$`, 'u'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Edit Deck')
    await expect(page.getByLabel('Name')).toHaveValue('Rename Me')
    await page.getByLabel('Name').fill('')
    await page.getByRole('button', { name: 'Save Deck' }).click()
    await expect(page.getByRole('group', { name: 'Deck Not Saved' })).toContainText("Name: can't be blank")
    await expect(page.getByLabel('Notes')).toHaveValue('still here')

    await page.getByLabel('Name').fill('Renamed Deck')
    await page.getByLabel('Format').selectOption('modern')
    await page.getByRole('button', { name: 'Save Deck' }).click()
    await expect(page).toHaveURL(new RegExp(`/decks/${id}$`, 'u'))
    await expect(page.getByRole('heading', { level: 1, name: 'Renamed Deck' })).toBeVisible()
    await expect(appAnnouncer(page)).toHaveText('Deck updated.')
    await expect(page.locator('.deck-header .lede')).toHaveText('Modern deck · 0 copies')
    await expect(page.locator('.deck-notes')).toHaveText('still here')
  })

  // Old: Show "searches Oracle cards and manages section entries from the deck page". The old
  // per-entry quantity form is gone: a quantity is changed with the card menu or by adding the
  // card again with a new quantity (both below), and a removal is the menu's Remove from deck,
  // so the old "quantity 0 removes" path has no counterpart.
  test('search the catalog and manage section entries', async ({ page }) => {
    await signInDeckUser(page, 'sections')
    const id = await createDeck(page, { name: 'Section Work', format: 'modern' })
    await openDeck(page, id, '?group=section')
    const panel = addCards(page)

    await searchCards(page, 'lightning bolt')
    await panel.getByLabel('Quantity').fill('2')
    await panel.getByRole('button', { name: 'Add to Mainboard: Lightning Bolt', exact: true }).click()
    await expect(appAnnouncer(page)).toHaveText('Added 2 copies of Lightning Bolt to Mainboard.')
    await expect(noticeStack(page)).toContainText('Added 2 copies of Lightning Bolt to Mainboard.')
    await expect(canvasCounts(page)).toHaveText('1 card · 2 copies')

    await chooseCardAction(page, 'Lightning Bolt', 'Add one copy')
    await expect(appAnnouncer(page)).toHaveText('Lightning Bolt: 3 copies. Undo is available in Notices.')
    await expect(noticeStack(page)).toContainText('Lightning Bolt: 3 copies.')
    await expect(canvasCounts(page)).toHaveText('1 card · 3 copies')

    await panel.getByLabel('Quantity').fill('4')
    await panel.getByRole('button', { name: 'Add to Mainboard: Lightning Bolt', exact: true }).click()
    await expect(appAnnouncer(page)).toHaveText('Lightning Bolt in Mainboard set to 4 copies.')
    await expect(canvasCounts(page)).toHaveText('1 card · 4 copies')

    await panel.getByLabel('Section').selectOption('sideboard')
    await panel.getByLabel('Quantity').fill('1')
    await panel.getByRole('button', { name: 'Add to Sideboard: Lightning Bolt', exact: true }).click()
    await expect(appAnnouncer(page)).toHaveText('Added 1 copy of Lightning Bolt to Sideboard.')
    await expect(canvasCounts(page)).toHaveText('2 cards · 5 copies')
    const deck = await readDeck(page, id)
    expect(deck.entries.map((entry) => [entry.section, entry.quantity]).sort()).toEqual([
      ['mainboard', 4],
      ['sideboard', 1],
    ])

    const sideboard = canvas(page).getByRole('region', { name: /^Sideboard/u })
    await chooseCardAction(page, 'Lightning Bolt', 'Remove from deck', sideboard)
    const dialog = page.getByRole('dialog', { name: 'Remove Lightning Bolt from the deck?' })
    await expect(dialog).toContainText('Every copy in Sideboard is removed.')
    await dialog.getByRole('button', { name: 'Confirm Remove' }).click()
    await expect(appAnnouncer(page)).toHaveText('Removed Lightning Bolt from the deck. Undo is available in Notices.')
    await expect(noticeStack(page)).toContainText('Removed Lightning Bolt from the deck.')
    await expect(sideboard).toHaveCount(0)
    await expect(canvasCounts(page)).toHaveText('1 card · 4 copies')
  })

  // Old: Show "renders a card-first deck canvas with view modes and context-menu quantity actions".
  test('view modes, grouping, and the card menu quantity actions', async ({ page }) => {
    await signInDeckUser(page, 'canvas')
    const id = await createDeck(page, { name: 'Canvas Deck', importText: '1 Counterspell\n' })
    await openDeck(page, id)
    const cards = canvas(page)
    await expect(cards.getByRole('radio', { name: 'Stacks' })).toBeChecked()
    await expect(cards.getByLabel('Group by')).toHaveValue('role')
    // Counterspell's role group (Other) and type group (Instant) differ, so the regrouping shows.
    await expect(cards.getByRole('heading', { level: 3, name: /^Other/u })).toBeVisible()

    await cards.getByLabel('Group by').selectOption('type')
    await expect(page).toHaveURL(/[?&]group=type/u)
    await expect(cards.getByRole('heading', { level: 3, name: /^Instant/u })).toBeVisible()
    await expect(cards.getByRole('heading', { level: 3, name: /^Other/u })).toHaveCount(0)

    await cards.getByRole('radio', { name: 'Grid' }).check()
    await expect(page).toHaveURL(/[?&]view=grid/u)
    await expect(cards.locator('.canvas-groups')).toHaveAttribute('data-view', 'grid')
    await expect(cards.getByRole('list', { name: 'Counterspell details' })).toBeVisible()

    await cards.getByRole('radio', { name: 'List' }).check()
    await expect(page).toHaveURL(/[?&]view=list/u)
    await expect(cards.locator('.canvas-groups')).toHaveAttribute('data-view', 'list')

    const menuButton = cards.getByRole('button', { name: 'Actions for Counterspell' })
    await menuButton.click()
    const menu = page.getByRole('menu', { name: 'Actions for Counterspell' })
    await expect(menu.getByRole('menuitem')).toHaveText(['Add one copy', 'Remove one copy', 'Set as commander', 'Remove from deck'])
    await expect(menu.getByRole('menuitem', { name: 'Remove one copy' })).toHaveAttribute('aria-disabled', 'true')
    await menu.getByRole('menuitem', { name: 'Add one copy' }).click()
    await expect(appAnnouncer(page)).toHaveText('Counterspell: 2 copies. Undo is available in Notices.')
    await expect(noticeStack(page)).toContainText('Counterspell: 2 copies.')
    await expect(menuButton).toBeFocused()
    expect((await readDeck(page, id)).entries).toMatchObject([{ oracleCardId: deckCards.counterspell, quantity: 2 }])

    await chooseCardAction(page, 'Counterspell', 'Remove one copy')
    await expect(appAnnouncer(page)).toHaveText('Counterspell: 1 copy. Undo is available in Notices.')
    await expect(noticeStack(page)).toContainText('Counterspell: 1 copy.')
  })

  // Old: Show "suppresses derived Commander color errors until a commander is selected". This
  // cannot fail today and is not counted as coverage: the spec keeps Commander validation out of
  // the browser, so no color error is ever shown. It stays as a guard if that changes.
  test('a Commander deck without a commander shows no color errors', async ({ page }) => {
    await signInDeckUser(page, 'no-commander')
    const id = await createDeck(page, { name: 'Colorless Plans', importText: '1 Lightning Bolt\n' })
    await openDeck(page, id)
    await expect(commandZone(page)).toContainText('No commander yet.')
    await expect(canvasCounts(page)).toHaveText('1 card · 1 copy')
    await expect(page.getByText(/outside the commander|commander missing|derived issue/iu)).toHaveCount(0)
  })

  // Old: Show "imports pasted deck lists as pending changes and saves them from the deck page".
  test('a pasted deck list waits as a preview until Save Changes', async ({ page }) => {
    await signInDeckUser(page, 'paste')
    const id = await createDeck(page, { name: 'Paste Deck', format: 'modern' })
    await openDeck(page, id)
    const panel = importPanel(page)
    await panel.getByLabel('Deck list').fill('4 Lightning Bolt\n2 Island\n')
    await panel.getByRole('button', { name: 'Preview Import' }).click()

    await expect(preview(page).getByRole('heading', { name: 'Pending Import Ready' })).toBeFocused()
    await expect(preview(page)).toContainText('Nothing has been saved yet. Save Changes applies this preview to the deck.')
    await expect(preview(page)).toContainText('2 entries added')
    await expect(preview(page)).toContainText('Matched Lightning Bolt')
    await expect(appAnnouncer(page)).toHaveText('Preview ready: 2 entries added. Nothing has been saved.')
    expect((await readDeck(page, id)).entries).toEqual([])

    await panel.getByRole('button', { name: 'Save Changes' }).click()
    await expect(importNotice(page)).toHaveText('Import saved: 2 entries added.')
    await expect(importNotice(page)).toBeFocused()
    await expect(canvasCounts(page)).toHaveText('2 cards · 6 copies')
    await expect(preview(page)).toHaveCount(0)
    expect((await readDeck(page, id)).entries.map((entry) => entry.quantity).sort()).toEqual([2, 4])
  })

  // Old: Show "imports uploaded deck lists as pending changes and saves them from the deck page".
  test('an uploaded deck list waits as a preview until Save Changes', async ({ page }) => {
    await signInDeckUser(page, 'upload')
    const id = await createDeck(page, { name: 'Upload Deck', format: 'modern' })
    await openDeck(page, id)
    const panel = importPanel(page)
    await panel.getByRole('radio', { name: /Replace all/u }).check()
    await panel.getByRole('radio', { name: 'Upload a file' }).check()
    await panel.getByLabel('Deck-list file').setInputFiles({
      name: 'deck.txt',
      mimeType: 'text/plain',
      buffer: Buffer.from('3 Counterspell\n'),
    })
    await panel.getByRole('button', { name: 'Preview Import' }).click()

    await expect(preview(page).getByRole('heading', { name: 'Pending Import Ready' })).toBeFocused()
    await expect(preview(page)).toContainText('Replace all')
    await expect(preview(page)).toContainText('1 entry added')
    expect((await readDeck(page, id)).entries).toEqual([])

    await panel.getByRole('button', { name: 'Save Changes' }).click()
    await expect(importNotice(page)).toHaveText('Import saved: 1 entry added.')
    await expect(canvasCounts(page)).toHaveText('1 card · 3 copies')
    expect((await readDeck(page, id)).entries).toMatchObject([{ oracleCardId: deckCards.counterspell, quantity: 3 }])
  })

  // Old: Show "surfaces unsupported and invalid deck import uploads". An oversized list is now an
  // incomplete preview with the size issue; 413 is only beyond the 512 KiB body limit.
  test('unsupported, undecodable, and oversized uploads are refused', async ({ page }) => {
    await signInDeckUser(page, 'bad-upload')
    const id = await createDeck(page, { name: 'Upload Checks', format: 'modern' })
    await openDeck(page, id)
    const panel = importPanel(page)
    await panel.getByRole('radio', { name: 'Upload a file' }).check()
    const fileInput = panel.getByLabel('Deck-list file')

    for (const [name, content] of [
      ['deck.csv', 'Quantity,Name\n1,Opt\n'],
      ['deck.dek', '<Deck></Deck>'],
      ['deck', '1 Opt\n'],
    ] as const) {
      await fileInput.setInputFiles({ name, mimeType: 'text/plain', buffer: Buffer.from(content) })
      await panel.getByRole('button', { name: 'Preview Import' }).click()
      await expect(panel.locator('#deck-import-file-error')).toHaveText('Upload a .txt, .dec, .deck, or .list deck-list file.')
      await expect(fileInput).toBeFocused()
      await expect(preview(page)).toHaveCount(0)
    }

    await fileInput.setInputFiles({ name: 'deck.txt', mimeType: 'text/plain', buffer: Buffer.from([255, 254, 253]) })
    await panel.getByRole('button', { name: 'Preview Import' }).click()
    await expect(preview(page).getByRole('heading', { name: 'Import Needs Attention' })).toBeFocused()
    await expect(preview(page)).toContainText('Deck import text must be UTF-8.')
    await expect(panel.getByRole('button', { name: 'Save Changes' })).toHaveCount(0)

    await fileInput.setInputFiles({ name: 'deck.txt', mimeType: 'text/plain', buffer: Buffer.from('1 Opt\n'.repeat(30_000)) })
    await expect(preview(page)).toHaveCount(0)
    await panel.getByRole('button', { name: 'Preview Import' }).click()
    await expect(preview(page).getByRole('heading', { name: 'Import Needs Attention' })).toBeFocused()
    await expect(preview(page)).toContainText('Deck import text is too large.')
    await expect(panel.getByRole('button', { name: 'Save Changes' })).toHaveCount(0)
    expect((await readDeck(page, id)).entries).toEqual([])
  })

  // Old: Show "keeps duplicate adds deterministic and surfaces invalid deck-entry input". The
  // forged inputs go through the app's own request, rewritten on the way out.
  test('a repeated add sets the quantity, and invalid entry input is shown in place', async ({ page }) => {
    await signInDeckUser(page, 'duplicates')
    const id = await createDeck(page, { name: 'Duplicate Adds', format: 'modern' })
    await openDeck(page, id)
    const panel = addCards(page)
    const add = panel.getByRole('button', { name: 'Add to Mainboard: Lightning Bolt', exact: true })

    await searchCards(page, 'lightning bolt')
    await panel.getByLabel('Quantity').fill('1')
    await add.click()
    await expect(appAnnouncer(page)).toHaveText('Added 1 copy of Lightning Bolt to Mainboard.')
    await panel.getByLabel('Quantity').fill('3')
    await add.click()
    await expect(appAnnouncer(page)).toHaveText('Lightning Bolt in Mainboard set to 3 copies.')
    await expect(canvasCounts(page)).toHaveText('1 card · 3 copies')
    expect((await readDeck(page, id)).entries).toMatchObject([{ section: 'mainboard', quantity: 3 }])

    await panel.getByLabel('Quantity').fill('-1')
    await add.click()
    await expect(panel.locator('#deck-search-quantity-error')).toHaveText('Enter a whole number of copies, at least 1.')
    await expect(panel.getByLabel('Quantity')).toBeFocused()

    await panel.getByLabel('Quantity').fill('1')
    await forgeEntryBody(page, { section: 'command_zone', quantity: -1, oracleCardId: '8fffffff-ffff-4fff-8fff-ffffffffffff' })
    await add.click()
    await expect(panel.locator('#deck-search-section-error')).toHaveText('is invalid')
    await expect(panel.locator('#deck-search-quantity-error')).toHaveText('must be greater than 0')
    await expect(panel.getByRole('alert')).toHaveText('does not exist')

    await forgeEntryBody(page, { oracleCardId: '8fffffff-ffff-4fff-8fff-ffffffffffff' })
    await add.click()
    await expect(panel.getByRole('alert')).toHaveText('does not exist')
    await expect(panel.locator('#deck-search-section-error')).toHaveCount(0)
    expect((await readDeck(page, id)).entries).toMatchObject([{ section: 'mainboard', quantity: 3 }])

    await panel.getByLabel('Card name').fill('   ')
    await panel.getByRole('button', { name: 'Search', exact: true }).click()
    await expect(panel.locator('.deck-search-status')).toHaveText('Type a card name to search the catalog.')
  })

  // Old: Show "sets and removes an explicit commander from catalog search results".
  test('set and remove a commander from the catalog search', async ({ page }) => {
    await signInDeckUser(page, 'commander')
    const id = await createDeck(page, { name: 'Superfriends' })
    await openDeck(page, id)
    await expect(commandZone(page)).toContainText('No commander yet.')

    await searchCards(page, 'Atraxa')
    await addCards(page).getByRole('button', { name: "Set as commander: Atraxa, Praetors' Voice", exact: true }).click()
    await expect(appAnnouncer(page)).toHaveText("Atraxa, Praetors' Voice is now a commander.")
    await expect(commandZone(page)).toContainText("Atraxa, Praetors' Voice")
    await expect(canvasCounts(page)).toHaveText('0 cards · 0 copies')
    const deck = await readDeck(page, id)
    expect(deck.commanders).toMatchObject([{ oracleCardId: deckCards.atraxa }])
    expect(deck.entries).toEqual([])

    await commandZone(page).getByRole('button', { name: "Remove Atraxa, Praetors' Voice as commander" }).click()
    const dialog = page.getByRole('dialog', { name: "Remove Atraxa, Praetors' Voice as commander?" })
    await dialog.getByRole('button', { name: 'Confirm Remove' }).click()
    await expect(appAnnouncer(page)).toHaveText("Atraxa, Praetors' Voice is no longer a commander.")
    await expect(commandZone(page)).toContainText('No commander yet.')
    expect((await readDeck(page, id)).commanders).toEqual([])
  })

  // Old: Show "renders non-Commander decks as outside the current playtester target". The
  // playtest route is registered, so a Commander deck shows the link and this one must not.
  test('a non-Commander deck has no command zone and no Playtest link', async ({ page }) => {
    await signInDeckUser(page, 'modern')
    const id = await createDeck(page, { name: 'Modern Burn', format: 'modern' })
    await openDeck(page, id)
    await expect(page.getByRole('heading', { level: 2, name: 'Command Zone' })).toHaveCount(0)
    const actions = page.getByRole('navigation', { name: 'Deck actions' })
    await expect(actions.getByRole('link')).toHaveText(['All decks', 'Edit deck'])
    await expect(page.getByRole('link', { name: 'Playtest' })).toHaveCount(0)
  })

  // Old: Show "renders ownership coverage, explicit price anchors, and legality analytics". The
  // owned copy is added through the catalog's add-print dialog, as the user would.
  test('the report shows ownership, value, curve, colors, and legality', async ({ page }) => {
    await signInDeckUser(page, 'report')
    await page.goto(deckAt(`/catalog/mtg/cards/${boltCardId}`))
    await page.getByRole('button', { name: 'Add this print' }).click()
    const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
    await dialog.getByRole('radio', { name: 'Foil', exact: true }).check()
    await dialog.getByRole('spinbutton', { name: 'Quantity' }).fill('1')
    await dialog.getByRole('button', { name: 'Save Card' }).click()
    await expect(dialog).toBeHidden()

    const id = await createDeck(page, {
      name: 'Owned Burn',
      format: 'modern',
      importText: '4 Lightning Bolt\n2 Island\n3 Counterspell\n',
    })
    await openDeck(page, id, '?view=list')
    const report = page.getByRole('region', { name: 'Ownership And Value' })
    const metric = (name: string) => report.locator('.report-metrics div').filter({ hasText: name }).locator('dd')
    await expect(metric('Required copies')).toHaveText('9')
    await expect(metric('Owned copies')).toHaveText('1 of 9')
    await expect(metric('Missing copies')).toHaveText('8')
    await expect(metric('Owned value')).toHaveText(/^\$[\d,]+\.\d{2}( \(partial\))?$/u)
    await expect(metric('Missing value')).toHaveText(/^\$[\d,]+\.\d{2}( \(partial\))?$/u)
    for (const caption of ['Mana curve', 'Colors', 'Modern legality']) {
      await expect(report.getByRole('table', { name: caption })).toBeVisible()
    }
    await expect(report.getByRole('table', { name: 'Colors' })).toContainText('Red')
    await expect(report.getByRole('table', { name: 'Colors' })).toContainText('Blue')
    await expect(canvas(page).getByRole('list', { name: 'Lightning Bolt details' })).toContainText('1 of 4 owned')
    await expect(canvas(page).getByRole('list', { name: 'Counterspell details' })).toContainText('0 of 3 owned')
  })

  // Design: mode change after preview. The held preview is discarded and says why.
  test('changing the save mode after a preview discards it', async ({ page }) => {
    await signInDeckUser(page, 'mode-change')
    const id = await createDeck(page, { name: 'Mode Change', format: 'modern', importText: '1 Counterspell\n' })
    await openDeck(page, id)
    const panel = importPanel(page)
    await panel.getByLabel('Deck list').fill('2 Island\n')
    await panel.getByRole('button', { name: 'Preview Import' }).click()
    await expect(preview(page)).toContainText('Merge and add')

    await panel.getByRole('radio', { name: /Replace all/u }).check()
    await expect(preview(page)).toHaveCount(0)
    await expect(importNotice(page)).toHaveText('Import the selected save mode again.')

    await panel.getByRole('button', { name: 'Preview Import' }).click()
    await expect(preview(page)).toContainText('Replace all')
    await expect(preview(page)).toContainText('1 entry added, 1 entry removed')
    await panel.getByRole('button', { name: 'Save Changes' }).click()
    await expect(importNotice(page)).toHaveText('Import saved: 1 entry added, 1 entry removed.')
    expect((await readDeck(page, id)).entries).toMatchObject([{ oracleCardId: deckCards.island, quantity: 2 }])
  })

  // Design: stale save. Another tab changes the deck between the preview and Save Changes.
  test('a save after the deck changed elsewhere is refused as stale', async ({ page }) => {
    await signInDeckUser(page, 'stale')
    const id = await createDeck(page, { name: 'Stale Save', format: 'modern' })
    await openDeck(page, id)
    const panel = importPanel(page)
    await panel.getByLabel('Deck list').fill('2 Island\n')
    await panel.getByRole('button', { name: 'Preview Import' }).click()
    await expect(preview(page).getByRole('heading', { name: 'Pending Import Ready' })).toBeVisible()

    const changed = await sendDeckRequest(page, 'PUT', `/app-api/decks/${id}/entries`, {
      section: 'mainboard',
      oracleCardId: deckCards.solRing,
      catalogPrintId: null,
      quantity: 1,
    })
    expect(changed.status).toBe(200)

    await panel.getByRole('button', { name: 'Save Changes' }).click()
    const stale = 'The deck or catalog changed since the preview. Import the deck list again.'
    await expect(importNotice(page)).toHaveText(stale)
    await expect(importNotice(page)).toBeFocused()
    await expect(appAnnouncer(page)).toHaveText(stale)
    await expect(preview(page)).toHaveCount(0)
    await expect(canvasCounts(page)).toHaveText('1 card · 1 copy')
    await expect(canvas(page).getByText('Sol Ring', { exact: true })).toBeVisible()
    expect((await readDeck(page, id)).entries).toMatchObject([{ oracleCardId: deckCards.solRing, quantity: 1 }])
  })

  // Design: URL view state. An invalid `view` or `group` is dropped and the default applies.
  test('an invalid view or group is dropped from the URL', async ({ page }) => {
    await signInDeckUser(page, 'url-state')
    const id = await createDeck(page, { name: 'URL State', importText: '1 Sol Ring\n' })
    await openDeck(page, id, '?view=bogus&group=type')
    await expect(page).toHaveURL(new RegExp(`/decks/${id}\\?group=type$`, 'u'))
    await expect(canvas(page).getByRole('radio', { name: 'Stacks' })).toBeChecked()
    await expect(canvas(page).getByLabel('Group by')).toHaveValue('type')

    await openDeck(page, id, '?view=grid&group=nope')
    await expect(page).toHaveURL(new RegExp(`/decks/${id}\\?view=grid$`, 'u'))
    await expect(canvas(page).getByRole('radio', { name: 'Grid' })).toBeChecked()
    await expect(canvas(page).getByLabel('Group by')).toHaveValue('role')

    await page.reload()
    await expect(canvas(page).getByRole('radio', { name: 'Grid' })).toBeChecked()
    await expectNoClientSecrets(page, 'signed-in')
  })
})

test.describe('deck route protection', () => {
  // Old: route protection "redirects anonymous users from authenticated deck routes".
  test('anonymous visitors are sent to sign-in from every deck route', async ({ page }) => {
    for (const path of ['/decks', '/decks/new', `/decks/${deckCards.atraxa}`, `/decks/${deckCards.atraxa}/edit`]) {
      await page.goto(deckAt(path))
      await expect(page).toHaveURL(/\/users\/log-in/u)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    }
  })

  // Old: Index "lists only the signed-in user's decks" and route protection "redirects cross-user
  // and malformed deck ids back to the scoped index", with two real users. Another user's deck
  // and a malformed id show not-found in place.
  test('two users: each sees only their own decks, and the other deck is not found', async ({ browser, page }) => {
    test.slow()
    await signInDeckUser(page, 'owner')
    const privateId = await createDeck(page, { name: 'Private Brew' })

    const otherContext = await browser.newContext()
    try {
      const other = await otherContext.newPage()
      await signIn(other, deckServer(), { email: uniqueEmail('decks-other') })
      await createDeck(other, { name: 'Hidden Combo' })

      await other.goto(deckAt('/decks'))
      await expect(other.getByRole('link', { name: 'Hidden Combo', exact: true })).toBeVisible()
      await expect(other.getByText('Private Brew')).toHaveCount(0)
      for (const path of [`/decks/${privateId}`, `/decks/${privateId}/edit`, '/decks/not-a-uuid']) {
        await other.goto(deckAt(path))
        await expect(other.getByRole('heading', { level: 1 })).toHaveText('Deck Not Found')
        await expect(other.getByRole('link', { name: 'Back To Decks' })).toBeVisible()
        await expect(other.getByText('Private Brew')).toHaveCount(0)
      }
      const forged = await sendDeckRequest(other, 'PATCH', `/app-api/decks/${privateId}`, { name: 'Taken' })
      expect(forged.status).toBe(404)
    } finally {
      await otherContext.close()
    }

    await page.goto(deckAt('/decks'))
    await expect(page.getByRole('link', { name: 'Private Brew', exact: true })).toBeVisible()
    await expect(page.getByText('Hidden Combo')).toHaveCount(0)
    await openDeck(page, privateId)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Private Brew')
  })
})

// Design: the keyboard-only journey. Create a deck, add a card, use a card menu, preview and
// save an import, and delete the deck, with focus asserted after each step.
test('keyboard only: create, add a card, use the card menu, import, and delete', async ({ page }) => {
  test.slow()
  await signInDeckUser(page, 'keyboard')
  await page.goto(deckAt('/decks'))
  await expect(page.getByRole('heading', { level: 2, name: 'No Decks Yet' })).toBeVisible()

  // Create.
  await tabTo(page, page.getByRole('link', { name: 'New deck' }), 40)
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { level: 1, name: 'New Deck' })).toBeFocused()
  await tabTo(page, page.getByLabel('Name'))
  await page.keyboard.type('Keyboard Deck')
  await tabTo(page, page.getByRole('button', { name: 'Create Deck' }))
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { level: 1, name: 'Keyboard Deck' })).toBeFocused()
  await expect(appAnnouncer(page)).toHaveText('Deck created.')
  await expect(noticeStack(page)).toContainText('Deck created.')

  // Add a card.
  const panel = addCards(page)
  await tabTo(page, panel.getByLabel('Card name'), 40)
  await page.keyboard.type('Sol Ring')
  await page.keyboard.press('Enter')
  // Enter submits the search; focus stays in the search field.
  await expect(panel.getByLabel('Card name')).toBeFocused()
  const add = panel.getByRole('button', { name: 'Add to Mainboard: Sol Ring', exact: true })
  await expect(add).toBeVisible()
  await tabTo(page, add)
  await page.keyboard.press('Enter')
  await expect(appAnnouncer(page)).toHaveText('Added 1 copy of Sol Ring to Mainboard.')
  await expect(add).toBeFocused()

  // Use the card menu.
  const menuButton = canvas(page).getByRole('button', { name: 'Actions for Sol Ring' })
  await tabBackTo(page, menuButton)
  await page.keyboard.press('Enter')
  const menu = page.getByRole('menu', { name: 'Actions for Sol Ring' })
  await expect(menu.getByRole('menuitem', { name: 'Add one copy' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(appAnnouncer(page)).toHaveText('Sol Ring: 2 copies. Undo is available in Notices.')
  await expect(noticeStack(page)).toContainText('Sol Ring: 2 copies.')
  await expect(menuButton).toBeFocused()
  await page.keyboard.press('ArrowDown')
  await expect(menu.getByRole('menuitem', { name: 'Add one copy' })).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(menu).toBeHidden()
  await expect(menuButton).toBeFocused()

  // Preview and save an import.
  const importer = importPanel(page)
  await tabTo(page, importer.getByLabel('Deck list'), 40)
  await page.keyboard.type('2 Island')
  await tabTo(page, importer.getByRole('button', { name: 'Preview Import' }))
  await page.keyboard.press('Enter')
  await expect(preview(page).getByRole('heading', { name: 'Pending Import Ready' })).toBeFocused()
  await tabTo(page, importer.getByRole('button', { name: 'Save Changes' }))
  await page.keyboard.press('Enter')
  await expect(importNotice(page)).toBeFocused()
  await expect(importNotice(page)).toHaveText('Import saved: 1 entry added.')
  await expect(canvasCounts(page)).toHaveText('2 cards · 4 copies')

  // Delete the deck from the list.
  await tabBackTo(page, page.getByRole('link', { name: 'All decks' }), 80)
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { level: 1, name: 'Decks' })).toBeFocused()
  const remove = page.getByRole('button', { name: 'Delete Keyboard Deck' })
  await tabTo(page, remove)
  await page.keyboard.press('Enter')
  const dialog = page.getByRole('dialog', { name: 'Delete Keyboard Deck?' })
  await expect(dialog).toBeVisible()
  expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
  await tabTo(page, dialog.getByRole('button', { name: 'Confirm Delete' }))
  await page.keyboard.press('Enter')
  await expect(dialog).toBeHidden()
  await expect(page.getByRole('heading', { level: 2, name: 'No Decks Yet' })).toBeFocused()
  await expect(appAnnouncer(page)).toHaveText('Keyboard Deck was deleted.')
})

// Undo after the two deck changes that offer it, pressed on the real button in the notice stack.
test.describe('deck undo', () => {
  /** A deck with Counterspell in the sideboard (three copies) and Sol Ring in the mainboard. */
  async function openUndoDeck(page: Page, label: string): Promise<string> {
    await signInDeckUser(page, `undo-${label}`)
    const id = await createDeck(page, { name: 'Undo Deck', importText: '1 Sol Ring\n' })
    const added = await sendDeckRequest(page, 'PUT', `/app-api/decks/${id}/entries`, {
      section: 'sideboard',
      oracleCardId: deckCards.counterspell,
      catalogPrintId: null,
      quantity: 3,
    })
    expect(added.status).toBe(200)
    await openDeck(page, id, '?group=section')
    return id
  }

  function undoButton(page: Page) {
    return noticeStack(page).getByRole('button', { name: 'Undo' })
  }

  test('Undo puts a removed card back in its section with its copies, fifteen seconds later', async ({ page }) => {
    test.slow()
    const id = await openUndoDeck(page, 'removal')
    const sideboard = canvas(page).getByRole('region', { name: /^Sideboard/u })

    await chooseCardAction(page, 'Counterspell', 'Remove from deck', sideboard)
    await page.getByRole('dialog', { name: 'Remove Counterspell from the deck?' }).getByRole('button', { name: 'Confirm Remove' }).click()
    await expect(appAnnouncer(page)).toHaveText('Removed Counterspell from the deck. Undo is available in Notices.')
    await expect(sideboard).toHaveCount(0)
    await expect(canvasCounts(page)).toHaveText('1 card · 1 copy')

    // A notice with Undo is not timed: it is still there long after a timed one has left.
    await page.waitForTimeout(15_000)
    await expect(noticeStack(page)).toContainText('Removed Counterspell from the deck.')
    await undoButton(page).click()

    await expect(appAnnouncer(page)).toHaveText('Restored Counterspell to the deck.')
    await expect(noticeStack(page)).toContainText('Restored Counterspell to the deck.')
    await expect(undoButton(page)).toHaveCount(0)
    await expect(sideboard.getByRole('button', { name: 'Actions for Counterspell' })).toBeVisible()
    await expect(canvasCounts(page)).toHaveText('2 cards · 4 copies')

    await page.reload()
    await expect(canvas(page).getByRole('region', { name: /^Sideboard/u }).getByRole('button', { name: 'Actions for Counterspell' })).toBeVisible()
    const deck = await readDeck(page, id)
    expect(deck.entries.map((entry) => [entry.section, entry.oracleCardId, entry.quantity]).sort()).toEqual(
      [
        ['mainboard', deckCards.solRing, 1],
        ['sideboard', deckCards.counterspell, 3],
      ].sort(),
    )
  })

  test('Undo is reached and pressed by keyboard alone, from the card menu', async ({ page }) => {
    test.slow()
    await openUndoDeck(page, 'keyboard')
    const menuButton = canvas(page).getByRole('button', { name: 'Actions for Counterspell' })
    await menuButton.focus()
    await page.keyboard.press('Enter')
    const menu = page.getByRole('menu', { name: 'Actions for Counterspell' })
    await expect(menu.getByRole('menuitem', { name: 'Add one copy' })).toBeFocused()
    // Up from the first item wraps to the last, Remove from deck.
    await page.keyboard.press('ArrowUp')
    await expect(menu.getByRole('menuitem', { name: 'Remove from deck' })).toBeFocused()
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: 'Remove Counterspell from the deck?' })
    await tabTo(page, dialog.getByRole('button', { name: 'Confirm Remove' }))
    await page.keyboard.press('Enter')
    await expect(dialog).toBeHidden()
    await expect(appAnnouncer(page)).toHaveText('Removed Counterspell from the deck. Undo is available in Notices.')

    // Tab reaches the Notices region after the page content, with a visible focus ring on the way.
    await tabTo(page, undoButton(page), 80)
    await expectVisibleFocus(undoButton(page))
    await page.keyboard.press('Enter')

    await expect(appAnnouncer(page)).toHaveText('Restored Counterspell to the deck.')
    await expect(canvas(page).getByRole('button', { name: 'Actions for Counterspell' })).toBeVisible()
    // Focus stays in the stack, on the notice that replaced the one it was in.
    const dismiss = noticeStack(page).locator('[data-tone]').filter({ hasText: 'Restored Counterspell' }).getByRole('button', { name: 'Dismiss' })
    await expect(dismiss).toBeFocused()
    await expectVisibleFocus(dismiss)
  })

  test('Undo after two copies changes returns the count before the second', async ({ page }) => {
    const id = await openUndoDeck(page, 'copies')

    await chooseCardAction(page, 'Sol Ring', 'Add one copy')
    await expect(appAnnouncer(page)).toHaveText('Sol Ring: 2 copies. Undo is available in Notices.')
    await chooseCardAction(page, 'Sol Ring', 'Add one copy')
    await expect(appAnnouncer(page)).toHaveText('Sol Ring: 3 copies. Undo is available in Notices.')
    // One Undo at a time: the second change replaced the first one's notice.
    await expect(undoButton(page)).toHaveCount(1)
    await expect(noticeStack(page)).toContainText('Sol Ring: 3 copies.')

    await undoButton(page).click()
    await expect(appAnnouncer(page)).toHaveText('Sol Ring: back to 2 copies.')
    await expect(noticeStack(page)).toContainText('Sol Ring: back to 2 copies.')
    await expect(undoButton(page)).toHaveCount(0)
    await expect(canvasCounts(page)).toHaveText('2 cards · 5 copies')
    const deck = await readDeck(page, id)
    expect(deck.entries.find((entry) => entry.oracleCardId === deckCards.solRing)?.quantity).toBe(2)
  })

  test('no Undo notice shows once the deck is left', async ({ page }) => {
    await openUndoDeck(page, 'leave')
    await chooseCardAction(page, 'Sol Ring', 'Remove from deck')
    await page.getByRole('dialog', { name: 'Remove Sol Ring from the deck?' }).getByRole('button', { name: 'Confirm Remove' }).click()
    await expect(undoButton(page)).toBeVisible()

    await page.getByRole('link', { name: 'All decks' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Decks' })).toBeVisible()
    await expect(noticeStack(page)).toHaveCount(0)
  })
})
