import type { Router } from 'vue-router'

import { isSafeReturnPath, nextNavigation } from '@/api'

/**
 * Refuses link-token routes by the route name the router resolves, in addition to the
 * string rules the validator shares with the server. Token routes carry `meta.linkToken`.
 */
export function linkTokenRouteCheck(router: Router): (path: string) => boolean {
  const names = new Set(
    router
      .getRoutes()
      .filter((record) => record.meta['linkToken'] === true)
      .map((record) => record.name),
  )
  return (path) => {
    const name = router.resolve(path).name
    return name !== undefined && name !== null && names.has(name)
  }
}

/** The `returnUrl` query for `path`, or none when the path is not a safe return path. */
export function returnUrlQuery(router: Router, path: string): { returnUrl?: string } {
  return isSafeReturnPath(path, linkTokenRouteCheck(router)) ? { returnUrl: path } : {}
}

/**
 * Follows a validated sign-in `next`: a full-page navigation for the authorization resume path,
 * `router.replace` for everything else, and `/` when the value is refused.
 */
export async function followNext(router: Router, next: unknown): Promise<void> {
  const target = nextNavigation(next, window.location.origin, linkTokenRouteCheck(router))
  if (target.kind === 'assign') {
    window.location.assign(target.url)
    return
  }
  await router.replace(target.path)
}
