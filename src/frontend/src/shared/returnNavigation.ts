import type { RouteLocationNormalizedGeneric, RouteLocationRaw, Router } from 'vue-router'

import { isSafeReturnPath, linkTokenRoutes, nextNavigation, type LinkTokenKind } from '@/api'

import { dropLinkToken } from './linkTokenHolder'

/**
 * Why the sign-in page was opened; the page shows a message for each. The `-unsaved` variants
 * also say that nothing was saved, for a redirect that dropped a submitted or edited form.
 */
export type SignInReason =
  | 'sign-in-required'
  | 'session-expired'
  | 'session-expired-unsaved'
  | 'reauthentication-required'
  | 'reauthentication-required-unsaved'
  | 'reopen-link'

function isLinkTokenKind(value: unknown): value is LinkTokenKind {
  return linkTokenRoutes.some((route) => route.kind === value)
}

/**
 * Drops, unconsumed, any link token held for `route` (a link confirm page names its kind in
 * `meta.heldLinkToken`). Called whenever such a page is left or replaced without its view having
 * taken the token, so the token never outlives its page. A token of another kind, such as one
 * the next route's guard just held, is left alone.
 */
export function dropHeldLinkToken(route: Pick<RouteLocationNormalizedGeneric, 'meta'>): void {
  const held = route.meta['heldLinkToken']
  if (isLinkTokenKind(held)) {
    dropLinkToken(held)
  }
}

/**
 * The sign-in location for leaving `route` because it needs a (recent) sign-in, with a safe
 * return path and the reason the sign-in page shows.
 *
 * A link confirm page never returns to itself, because its token cannot come back: it carries
 * `meta.reopenLinkReturnPath`, so sign-in returns there and asks the user to reopen the link
 * (`reason=reopen-link`, whatever `reason` was asked for). Leaving such a page also drops any
 * token held for it (`meta.heldLinkToken`) unconsumed, so it cannot outlive the page.
 */
export function signInRedirect(
  router: Router,
  route: Pick<RouteLocationNormalizedGeneric, 'fullPath' | 'meta'>,
  reason: SignInReason,
): RouteLocationRaw {
  dropHeldLinkToken(route)
  const reopen = route.meta['reopenLinkReturnPath']
  if (typeof reopen === 'string') {
    return { name: 'log-in', query: { ...returnUrlQuery(router, reopen), reason: 'reopen-link' } }
  }
  return { name: 'log-in', query: { ...returnUrlQuery(router, withoutReason(route.fullPath)), reason } }
}

/**
 * `path` without its `reason` query parameters. A reason is a one-time message for the page it
 * was sent to, such as an external link outcome, and must not come back through a return path.
 * Only the query is edited, so the path itself reaches the validator exactly as it was.
 */
export function withoutReason(path: string): string {
  const hashAt = path.indexOf('#')
  const beforeHash = hashAt === -1 ? path : path.slice(0, hashAt)
  const hash = hashAt === -1 ? '' : path.slice(hashAt)
  const queryAt = beforeHash.indexOf('?')
  if (queryAt === -1) {
    return path
  }
  const kept = beforeHash
    .slice(queryAt + 1)
    .split('&')
    .filter((pair) => pair !== '' && pair.split('=')[0] !== 'reason')
  return `${beforeHash.slice(0, queryAt)}${kept.length > 0 ? `?${kept.join('&')}` : ''}${hash}`
}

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

/**
 * The full-page navigation `followNext` makes, through `window.location.assign`. An object, so a
 * test can observe the call: jsdom's `Location` methods cannot be replaced.
 */
export const fullPageNavigation = {
  assign(url: string): void {
    window.location.assign(url)
  },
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
    fullPageNavigation.assign(target.url)
    return
  }
  await router.replace(target.path)
}
