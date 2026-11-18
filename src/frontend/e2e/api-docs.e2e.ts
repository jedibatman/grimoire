import AxeBuilder from '@axe-core/playwright'
import type { Page, Request, TestInfo } from '@playwright/test'

import {
  expect,
  expectNoTokenInUrl,
  expectStorageAllowlist,
  server,
  signIn,
  test,
  uniqueEmail,
} from './support/fixtures'

// The interactive documentation page (design Decision 8): a signed-in user authorizes the page
// with `catalog:read` through the documentation client's PKCE flow, runs catalog search with the
// bearer token, and leaves no token in storage, the address, or history. The callback opened
// without its documentation page shows a static message and delivers nothing. Desktop only: the
// page is third-party Swagger UI markup, not a Vue route, so its axe findings are recorded, not
// enforced. Runs on the `accounts` server, whose catalog is available, with a fresh sign-in,
// because a grant changes server state and the shared catalog sessions are read-only.

const documentationClientId = '11111111-1111-1111-1111-111111111111'
const redirectPath = '/api/docs/oauth2-redirect'
const searchPath = '/api/v1/catalog/mtg/cards'

/** Records axe findings on the documentation page as an attachment, without failing. */
async function recordAxeFindings(page: Page, testInfo: TestInfo, label: string): Promise<void> {
  const results = await new AxeBuilder({ page }).analyze()
  const findings = results.violations.map((violation) => ({
    id: violation.id,
    impact: violation.impact,
    targets: violation.nodes.map((node) => node.target.join(' ')),
  }))
  await testInfo.attach(`axe findings: ${label}`, {
    body: JSON.stringify(findings, null, 2),
    contentType: 'application/json',
  })
}

function pathOf(request: Request): string {
  return new URL(request.url()).pathname
}

test.describe('API documentation page', () => {
  test('authorizes catalog:read with PKCE, runs catalog search, and keeps the token out of storage', async ({
    context,
    page,
  }, testInfo) => {
    test.skip(testInfo.project.name !== 'desktop-1440', 'The documentation page journey runs on desktop only.')
    const accounts = server('accounts')
    const origin = new URL(accounts).origin
    await signIn(page, accounts, { email: uniqueEmail('api-docs') })

    // 1. The page itself, not the Vue shell, at its canonical address.
    await page.goto(new URL('/api/docs', origin).href)
    await expect(page).toHaveURL(new URL('/api/docs/index.html', origin).href)
    await expect(page.locator('#app')).toHaveCount(0)
    await expect(page.getByRole('button', { name: /^Authorize/u }).first()).toBeVisible()
    await recordAxeFindings(page, testInfo, 'documentation page')

    // 2. Authorize catalog:read in a popup, and wait for the popup to close itself.
    const authorizeRequests: Request[] = []
    const tokenRequests: Request[] = []
    context.on('request', (request) => {
      if (pathOf(request) === '/openid/authorize') {
        authorizeRequests.push(request)
      } else if (pathOf(request) === '/oauth/token') {
        tokenRequests.push(request)
      }
    })

    await page.getByRole('button', { name: /^Authorize/u }).first().click()
    const modal = page.locator('.modal-ux')
    await expect(modal).toBeVisible()
    await recordAxeFindings(page, testInfo, 'authorization dialog')
    await modal.getByText('catalog:read', { exact: true }).click()
    const tokenResponse = page.waitForResponse((response) => new URL(response.url()).pathname === '/oauth/token')
    const popupOpened = page.waitForEvent('popup')
    // The pinned Swagger UI (Swashbuckle.AspNetCore.SwaggerUI 11.0.1) names its modal buttons with
    // aria-label: "Authorize" is "Apply given OAuth2 credentials", "Logout" is "Remove authorization".
    await modal.getByRole('button', { name: 'Apply given OAuth2 credentials', exact: true }).click()
    const popup = await popupOpened
    await popup.waitForEvent('close')
    const token = await tokenResponse
    expect(token.status()).toBe(200)
    const { access_token: accessToken = '' } = (await token.json()) as { access_token?: string }
    expect(accessToken).not.toBe('')
    await expect(modal.getByRole('button', { name: 'Remove authorization', exact: true })).toBeVisible()
    await modal.getByRole('button', { name: 'Close' }).click()

    // 3. An S256 challenge, the exact registered redirect, and no client secret anywhere.
    expect(authorizeRequests).toHaveLength(1)
    const authorize = new URL(authorizeRequests[0]?.url() ?? '')
    expect(authorize.searchParams.get('client_id')).toBe(documentationClientId)
    expect(authorize.searchParams.get('response_type')).toBe('code')
    expect(authorize.searchParams.get('redirect_uri')).toBe(`${origin}${redirectPath}`)
    expect(authorize.searchParams.get('code_challenge_method')).toBe('S256')
    expect(authorize.searchParams.get('code_challenge') ?? '').toMatch(/^[\w-]{43}$/u)
    expect(authorize.searchParams.get('scope')?.split(' ') ?? []).toContain('catalog:read')
    expect(authorize.searchParams.has('client_secret')).toBe(false)
    expect(tokenRequests).toHaveLength(1)
    const redeemed = new URLSearchParams(tokenRequests[0]?.postData() ?? '')
    expect(redeemed.get('grant_type')).toBe('authorization_code')
    expect(redeemed.get('redirect_uri')).toBe(`${origin}${redirectPath}`)
    expect(redeemed.get('code_verifier') ?? '').not.toBe('')
    expect(redeemed.has('client_secret')).toBe(false)
    expect(tokenRequests[0]?.headers()['authorization']).toBeUndefined()

    // 4. Try it out on catalog search, with the bearer token.
    const search = page.locator('.opblock').filter({ hasText: 'searchCatalogCards' })
    await search.locator('.opblock-summary').first().click()
    await search.getByRole('button', { name: 'Try it out' }).click()
    const searched = page.waitForResponse((response) => new URL(response.url()).pathname === searchPath)
    await search.getByRole('button', { name: 'Execute' }).click()
    const response = await searched
    expect(response.status()).toBe(200)
    expect(response.request().headers()['authorization']).toBe(`Bearer ${accessToken}`)
    await expect(search.locator('.live-responses-table tbody .response-col_status').first()).toHaveText('200')

    // 5. No token in storage, the address, or history.
    await expectStorageAllowlist(page)
    expectNoTokenInUrl(page.url())
    expect(page.url()).not.toContain(accessToken)
    const history = await page.evaluate(() => JSON.stringify(window.history.state) + window.location.hash)
    expect(history).not.toContain(accessToken)
    const stored = await page.evaluate(() =>
      JSON.stringify([Object.entries(window.localStorage), Object.entries(window.sessionStorage)]),
    )
    expect(stored).not.toContain(accessToken)

    // 6. The callback without its documentation page: a static message, nothing delivered, no error.
    const orphan = await context.newPage()
    const errors: string[] = []
    orphan.on('pageerror', (error) => errors.push(error.message))
    orphan.on('console', (message) => {
      if (message.type() === 'error') {
        errors.push(message.text())
      }
    })
    await orphan.goto(new URL(`${redirectPath}?code=unused&state=unused`, origin).href)
    await expect(orphan.getByText(/return to the API documentation page/iu)).toBeVisible()
    expect(await orphan.evaluate(() => window.opener)).toBeNull()
    await recordAxeFindings(orphan, testInfo, 'callback without opener')
    expect(errors).toEqual([])
    await orphan.close()
  })
})
