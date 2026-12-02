import type { Page } from '@playwright/test'

import { expect } from './fixtures'

// Collection e2e helpers. The seeded collection fixture users sign in through a stored session
// (`catalogAccount: 'collection-owner'` or `'collection-other'`), once per project.

/** The app-wide polite announcer, where saves and deletes report their outcome. */
export function appAnnouncer(page: Page) {
  return page.getByTestId('app-announcer')
}

/** The polite live region on the collection routes. */
export function collectionStatus(page: Page) {
  return page.locator('.collection-status')
}

/**
 * Creates a manual entry through `/cards/new` and waits for the list. Only for fresh
 * `uniqueEmail` users: the seeded fixture users stay read-only.
 */
export async function createManualCard(page: Page, baseUrl: string, name: string): Promise<void> {
  await page.goto(new URL('/cards/new?game=other&acquisition_context=manual', baseUrl).href)
  await page.getByRole('textbox', { name: 'Card name' }).fill(name)
  await page.getByRole('combobox', { name: 'Finish' }).selectOption('nonfoil')
  await page.getByRole('button', { name: 'Save Card' }).click()
  await expect(page).toHaveURL(/\/cards$/u)
  await expect(page.getByRole('link', { name, exact: true })).toBeVisible()
}

const manaBoxHeader =
  'Binder Name,Binder Type,Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,' +
  'Purchase price,Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added'

/**
 * A ManaBox collection export of prints in the shared catalog read fixture: two Lightning Bolt
 * STA #105 foil, three Fire // Ice UMA #225 foil, and one row no print matches.
 */
export const manaBoxExport = {
  name: 'manabox-export.csv',
  mimeType: 'text/csv',
  buffer: Buffer.from(
    [
      manaBoxHeader,
      'Red,binder,Lightning Bolt,STA,Strixhaven Mystical Archive,105,foil,rare,2,1,b14fae63-2e82-49c1-8e62-d84a65f27479,1.00,false,false,false,near_mint,en,false,USD,2026-11-30T18:04:11Z',
      'Red,binder,Fire // Ice,UMA,Ultimate Masters,225,foil,uncommon,3,2,3f822331-315e-4297-bb69-f1069032c6c5,1.00,false,false,false,good,en,false,USD,2026-11-30T18:04:12Z',
      'Red,binder,No Such Card,ZZZ,Nowhere,1,normal,common,1,3,,0.10,false,false,false,near_mint,en,false,USD,2026-11-30T18:04:13Z',
      '',
    ].join('\n'),
  ),
}

/** A CSV from another app, whose header has no `Scryfall ID` or `Foil` column. */
export const otherAppExport = {
  name: 'other-app.csv',
  mimeType: 'text/csv',
  buffer: Buffer.from('Card Name,Set Code,Card Number,Quantity\nLightning Bolt,STA,105,1\n'),
}
