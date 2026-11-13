import createClient from 'openapi-fetch'

import type { paths } from './generated/schema'

/**
 * Same-origin transport for target endpoints. The origin comes from the page itself, so release
 * builds hit ASP.NET Core directly and the Vite dev server proxies `/app-api/**` and `/health/**`.
 */
export const transport = createClient<paths>({
  baseUrl: globalThis.location.origin,
  // Resolve fetch per request rather than capturing it at module load.
  fetch: (request) => globalThis.fetch(request),
})
