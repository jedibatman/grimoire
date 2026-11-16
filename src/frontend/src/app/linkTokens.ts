import { matchLinkTokenPath } from '@/api'
import { holdLinkToken } from '@/shared/linkTokenHolder'

/**
 * The cold-load half of link-token handling. `main.ts` runs this before it builds the history
 * and router, so a token in the opening address moves into the in-memory holder and the address
 * becomes its token-free confirm path before Vue Router reads the location. In-app navigations
 * are covered by each token route's `beforeEnter`.
 *
 * Returns true when it removed a token.
 */
export function stripColdLoadLinkToken(
  location: Pick<Location, 'pathname'> = window.location,
  history: Pick<History, 'state' | 'replaceState'> = window.history,
): boolean {
  const match = matchLinkTokenPath(location.pathname)
  if (match === null) {
    return false
  }
  holdLinkToken(match.kind, match.token)
  // The query and fragment go too: a mailed link carries neither, and nothing may ride along.
  history.replaceState(history.state, '', match.confirmPath)
  return true
}
