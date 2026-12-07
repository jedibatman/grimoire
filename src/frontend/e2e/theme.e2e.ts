import type { Page, Request } from '@playwright/test'

import {
  expect,
  expectSignedOut,
  expectStorageAllowlist,
  openAccountMenu,
  server,
  signIn,
  signOut,
  test,
  themeStorageKey,
  uniqueEmail,
} from './support/fixtures'

// Theme evidence (design Decision 9): the stored choice applies before the app renders, follows
// the system in system mode, survives sign-out and sign-in, never travels to the server, and is
// local to one browser profile.

declare global {
  interface Window {
    /**
     * `data-theme` on <html> when the parser first inserted <body>, recorded by the init script:
     * after every head script, before any module script (the app bundle) runs.
     */
    __themeAtBody?: string | null
  }
}

/**
 * Records the theme at the moment <body> is inserted. Only a render-blocking head script can
 * have set it by then: the app's module entry is deferred until the document is parsed, so if the
 * theme head script were removed this records no theme even though the app would set one later.
 */
async function recordThemeAtBody(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const record = () => {
      if (window.__themeAtBody !== undefined || document.body === null) {
        return false
      }
      window.__themeAtBody = document.documentElement.getAttribute('data-theme')
      return true
    }
    const observer = new MutationObserver(() => {
      if (record()) {
        observer.disconnect()
      }
    })
    observer.observe(document, { childList: true, subtree: true })
  })
}

async function themeAtBody(page: Page): Promise<string | null | undefined> {
  await expect(page.locator('#app > *').first()).toBeAttached()
  return page.evaluate(() => window.__themeAtBody)
}

function root(page: Page) {
  return page.locator('html')
}

function themeRadio(page: Page, name: 'System' | 'Light' | 'Dark') {
  return page.getByRole('group', { name: 'Theme' }).getByRole('radio', { name })
}

test.describe('theme on an anonymous page', { tag: '@not_ready' }, () => {
  test('a stored choice applies before the first render and overrides the system', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' })
    await recordThemeAtBody(page)
    await page.goto(server('not_ready'))
    await expect(themeRadio(page, 'System')).toBeChecked()
    expect(await themeAtBody(page)).toBe('light')

    await themeRadio(page, 'Dark').check()
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')
    await expect(root(page)).toHaveAttribute('data-theme-preference', 'dark')
    expect(await page.evaluate((key) => window.localStorage.getItem(key), themeStorageKey)).toBe('dark')

    await page.reload()
    expect(await themeAtBody(page)).toBe('dark')
    await expect(themeRadio(page, 'Dark')).toBeChecked()
    // The page background follows the palette, not a hard-coded color.
    const background = await page.evaluate(() => getComputedStyle(document.body).backgroundColor)
    expect(background).toBe('rgb(24, 22, 31)')
    await expectStorageAllowlist(page)
  })

  test('system mode follows the operating system as it changes, and removes the stored key', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' })
    await recordThemeAtBody(page)
    await page.goto(server('not_ready'))
    expect(await themeAtBody(page)).toBe('dark')
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')

    await page.emulateMedia({ colorScheme: 'light' })
    await expect(root(page)).toHaveAttribute('data-theme', 'light')
    await page.emulateMedia({ colorScheme: 'dark' })
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')

    await themeRadio(page, 'Light').check()
    await page.emulateMedia({ colorScheme: 'dark' })
    await expect(root(page)).toHaveAttribute('data-theme', 'light')
    await themeRadio(page, 'System').check()
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')
    expect(await page.evaluate(() => Object.keys(window.localStorage))).toEqual([])
  })

  test('a choice made in one tab reaches another tab of the same profile', async ({ context, page }) => {
    await page.goto(server('not_ready'))
    const other = await context.newPage()
    await other.goto(server('not_ready'))

    await themeRadio(page, 'Dark').check()
    await expect(root(other)).toHaveAttribute('data-theme', 'dark')
    await expect(themeRadio(other, 'Dark')).toBeChecked()
    await other.close()
  })

  test('a fresh browser context does not inherit the choice', async ({ browser, page }) => {
    await page.emulateMedia({ colorScheme: 'light' })
    await page.goto(server('not_ready'))
    await themeRadio(page, 'Dark').check()
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')

    const fresh = await browser.newContext({ colorScheme: 'light' })
    try {
      const freshPage = await fresh.newPage()
      await freshPage.goto(server('not_ready'))
      await expect(root(freshPage)).toHaveAttribute('data-theme', 'light')
      await expect(root(freshPage)).toHaveAttribute('data-theme-preference', 'system')
      expect(await freshPage.evaluate(() => Object.keys(window.localStorage))).toEqual([])
    } finally {
      await fresh.close()
    }
  })
})

test.describe('theme across the account session', () => {
  test('survives sign-out and sign-in, and no account or session request carries it', async ({ page }) => {
    const accounts = server('accounts')
    const accountRequests: Request[] = []
    page.on('request', (request) => {
      const path = new URL(request.url()).pathname
      if (path.startsWith('/app-api/account') || path.startsWith('/users/') || path.startsWith('/openid/')) {
        accountRequests.push(request)
      }
    })

    await page.emulateMedia({ colorScheme: 'light' })
    await page.goto(accounts)
    await themeRadio(page, 'Dark').check()
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')

    await signIn(page, accounts, { email: uniqueEmail('theme') })
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')
    // Signed in, the theme control is in the account menu.
    await expect(page.getByRole('group', { name: 'Theme' })).toHaveCount(0)
    const menu = await openAccountMenu(page)
    await expect(menu.getByRole('group', { name: 'Theme' }).getByRole('radio', { name: 'Dark' })).toBeChecked()

    await signOut(page)
    await expectSignedOut(page)
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')

    await page.reload()
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')
    await signIn(page, accounts, { email: uniqueEmail('theme-again') })
    await expect(root(page)).toHaveAttribute('data-theme', 'dark')

    expect(accountRequests.length).toBeGreaterThan(0)
    for (const request of accountRequests) {
      const sent = [request.url(), request.postData() ?? '', JSON.stringify(await request.allHeaders())].join('\n')
      expect(sent, `${request.method()} ${request.url()}`).not.toMatch(/grimoire:theme|data-theme|"theme"/u)
    }
    expect((await page.context().cookies()).map((cookie) => cookie.name)).not.toContain(themeStorageKey)
    await expectStorageAllowlist(page)
  })
})
