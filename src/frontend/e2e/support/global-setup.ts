import { serverEnvironment, startStack, waitForReadiness, type Teardown } from './stack'

/**
 * Default: build the disposable release-mode stack and expose its server URLs to the tests
 * through environment variables. External mode (`GRIMOIRE_E2E_BASE_URL`, for example the
 * validate-profile Compose stack on :4110): build nothing, treat that origin as the not-ready-catalog server
 * (a migrated app with no completed import), and let the config run only `@not_ready` tests.
 *
 * In external mode the base URL must be the stack's `Identity:Issuer` origin, because mailed
 * sign-in links open there and cookies are scoped to that host. The sign-in helper fails with a
 * named error when a mailed link points anywhere else.
 */
export default async function globalSetup(): Promise<Teardown | undefined> {
  const external = process.env['GRIMOIRE_E2E_BASE_URL']
  if (external) {
    const origin = new URL(external).origin
    if (external.replace(/\/$/u, '') !== origin) {
      throw new Error(`GRIMOIRE_E2E_BASE_URL must be an origin with no path, the stack's Identity:Issuer (got ${external}).`)
    }
    await waitForReadiness(origin, 'not_ready')
    process.env[serverEnvironment.not_ready] = origin
    return undefined
  }

  return startStack()
}
