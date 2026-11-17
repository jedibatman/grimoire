import { expect, expectAxeClean, expectNoHorizontalOverflow, server, test, uniqueEmail } from './support/fixtures'
import { lowAccessRequestLimit } from './support/stack'

// Its own server with a low per-address access-request limit, so no other test spends it.
test.describe('access-request rate limit', () => {
  test('refuses requests past the limit with a readable alert', async ({ page }) => {
    const logIn = new URL('/users/log-in', server('rate-limited')).href
    // The limit is per minute and per client address, and the other project may already have
    // spent some of it, so the refusal comes at the latest on attempt limit + 1.
    let accepted = 0
    for (let attempt = 0; attempt <= lowAccessRequestLimit; attempt += 1) {
      await page.goto(logIn)
      await page.getByLabel('Email').fill(uniqueEmail('limited'))
      const response = page.waitForResponse((candidate) => new URL(candidate.url()).pathname === '/app-api/account/access-requests')
      await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
      if ((await response).status() === 429) {
        break
      }
      accepted += 1
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
    }

    expect(accepted).toBeLessThanOrEqual(lowAccessRequestLimit)
    await expect(page.getByRole('alert')).toHaveText(/^Too many sign-in requests\. (Try again in \d+ seconds|Wait a minute, then try again)\.$/u)
    expect(new URL(page.url()).pathname).toBe('/users/log-in')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
  })
})
