import { serverEnvironment, startStack, waitForReadiness, type Teardown } from './stack'

/**
 * Default: build the disposable release-mode stack and expose its three server URLs to the
 * tests through environment variables. External mode (`GRIMOIRE_E2E_BASE_URL`, for example
 * the Compose stack on :4100): build nothing, treat that origin as the absent-catalog server,
 * and let the config run only `@absent` tests.
 */
export default async function globalSetup(): Promise<Teardown | undefined> {
  const external = process.env['GRIMOIRE_E2E_BASE_URL']
  if (external) {
    await waitForReadiness(external, 'absent')
    process.env[serverEnvironment.absent] = external
    return undefined
  }

  return startStack()
}
