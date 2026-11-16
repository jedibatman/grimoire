/**
 * Return-path and link-token rules shared with the server. Both sides read the same vectors from
 * `tests/Fixtures/return-path-vectors.json`, so a rule change here needs a matching vector and a
 * matching server change.
 */

export type LinkTokenKind = 'magic-link' | 'email-change' | 'external-approval'

export interface LinkTokenRoute {
  kind: LinkTokenKind
  /** Lower-case path segments before the token segment. */
  segments: readonly string[]
  /** The token-free route that replaces the token route in the address bar. */
  confirmPath: string
}

/** The three routes whose last segment is a one-time link token. */
export const linkTokenRoutes: readonly LinkTokenRoute[] = [
  { kind: 'magic-link', segments: ['users', 'log-in'], confirmPath: '/users/log-in/confirm' },
  {
    kind: 'email-change',
    segments: ['users', 'settings', 'confirm-email'],
    confirmPath: '/users/settings/confirm-email',
  },
  {
    kind: 'external-approval',
    segments: ['users', 'external-identities', 'confirm'],
    confirmPath: '/users/external-identities/confirm',
  },
]

export interface LinkTokenMatch {
  kind: LinkTokenKind
  token: string
  confirmPath: string
}

/** The only protocol path a return path may name, and the only one `location.assign` may open. */
export const authorizationContinuePath = '/openid/authorize/continue'

const maxReturnPathLength = 512

/** Unicode category Cc: C0, DEL, and C1. */
function hasControlCharacter(value: string): boolean {
  for (const character of value) {
    const code = character.codePointAt(0) ?? 0
    if (code <= 0x1f || (code >= 0x7f && code <= 0x9f)) {
      return true
    }
  }
  return false
}

/** The path before any query or fragment. */
function pathOf(value: string): string {
  const end = value.search(/[?#]/u)
  return end === -1 ? value : value.slice(0, end)
}

/**
 * Percent-decodes one segment strictly; a segment that cannot be decoded is compared raw, which
 * is what the shared vectors and Vue Router's own param decoding both do.
 */
function decodeSegment(segment: string): string {
  try {
    return decodeURIComponent(segment)
  } catch {
    return segment
  }
}

/**
 * Matches a link-token route the way the server does: split the path on `/` first, then
 * percent-decode each segment, compare case-insensitively, and ignore one trailing slash. So
 * `%2F` inside the token segment stays inside it.
 */
export function matchLinkTokenPath(value: string): LinkTokenMatch | null {
  let path = pathOf(value)
  if (!path.startsWith('/')) {
    return null
  }
  if (path.length > 1 && path.endsWith('/')) {
    path = path.slice(0, -1)
  }
  const segments = path.slice(1).split('/')

  for (const route of linkTokenRoutes) {
    if (segments.length !== route.segments.length + 1) {
      continue
    }
    const prefixMatches = route.segments.every(
      (expected, index) => decodeSegment(segments[index] ?? '').toLowerCase() === expected,
    )
    const rawToken = segments[route.segments.length] ?? ''
    if (!prefixMatches || rawToken === '') {
      continue
    }
    // The confirm route of the magic link shares the token route's shape; like Vue Router's
    // static segment, it matches only the literal (any case), not an encoded spelling.
    if (`/${[...route.segments, rawToken.toLowerCase()].join('/')}` === route.confirmPath) {
      continue
    }
    return { kind: route.kind, token: decodeSegment(rawToken), confirmPath: route.confirmPath }
  }
  return null
}

/**
 * True when `value` is a local return path the server would also accept: a single leading `/`
 * not followed by `/` or `\`, no `\`, well-formed percent-encoding everywhere (query included),
 * no dot segment or control character (raw or encoded), at most 512 characters, no link-token
 * route, and under `/openid/` or `/oauth/` (any case, including through an encoded slash) only
 * the exact authorization resume path.
 *
 * `isLinkTokenRoute` lets the app also refuse token routes by the route name its router resolves.
 */
export function isSafeReturnPath(
  value: unknown,
  isLinkTokenRoute: (path: string) => boolean = () => false,
): value is string {
  if (typeof value !== 'string' || value.length === 0 || value.length > maxReturnPathLength) {
    return false
  }
  if (!value.startsWith('/') || value[1] === '/' || value[1] === '\\' || value.includes('\\')) {
    return false
  }
  let decoded: string
  try {
    // Strict UTF-8: a truncated, non-hex, or overlong escape anywhere refuses the value.
    decoded = decodeURIComponent(value)
  } catch {
    return false
  }
  if (hasControlCharacter(value) || hasControlCharacter(decoded)) {
    return false
  }

  const segments = pathOf(value).slice(1).split('/').map(decodeSegment)
  if (segments.some((segment) => segment === '.' || segment === '..')) {
    return false
  }
  if (matchLinkTokenPath(value) !== null || isLinkTokenRoute(value)) {
    return false
  }

  // The decoded first segment, cut again at any slash or backslash it decoded to, compared
  // case-insensitively (the server's rule): `/openid%2Fauthorize` and `/openid%5Cauthorize` are
  // under `/openid/` too.
  const first = (segments[0] ?? '').toLowerCase().split(/[/\\]/u)[0]
  if (first === 'openid' || first === 'oauth') {
    return value === authorizationContinuePath
  }
  return true
}

/** A validated return path, or the local default `/`. */
export function safeReturnPath(
  value: unknown,
  isLinkTokenRoute: (path: string) => boolean = () => false,
): string {
  return isSafeReturnPath(value, isLinkTokenRoute) ? value : '/'
}

export type NextNavigation =
  | { kind: 'assign'; url: string }
  | { kind: 'route'; path: string }

/**
 * Decides how to follow a sign-in `next` value. Only the authorization resume path leaves the
 * SPA, through a full-page `location.assign`, and only when it parses to the current origin with
 * exactly that pathname and no query or fragment. Everything else is a validated router path.
 */
export function nextNavigation(
  next: unknown,
  origin: string,
  isLinkTokenRoute: (path: string) => boolean = () => false,
): NextNavigation {
  const path = safeReturnPath(next, isLinkTokenRoute)
  const parsed = path.includes('?') || path.includes('#') ? null : parseAgainst(path, origin)
  if (
    parsed !== null &&
    parsed.origin === origin &&
    parsed.pathname === authorizationContinuePath &&
    parsed.search === '' &&
    parsed.hash === ''
  ) {
    return { kind: 'assign', url: parsed.href }
  }
  return { kind: 'route', path }
}

function parseAgainst(path: string, origin: string): URL | null {
  try {
    return new URL(path, origin)
  } catch {
    return null
  }
}
