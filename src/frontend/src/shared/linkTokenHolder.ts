import type { LinkTokenKind } from '@/api'

/**
 * The single in-memory slot that carries a link token from its token route to the matching
 * confirm view. Nothing here touches storage, the URL, or router state, so a refresh or Back
 * leaves the slot empty and the confirm view asks the user to reopen the link.
 */
let held: { kind: LinkTokenKind; token: string } | null = null

/** Replaces whatever the slot held. An empty token clears it. */
export function holdLinkToken(kind: LinkTokenKind, token: string): void {
  held = token === '' ? null : { kind, token }
}

/** Empties the slot and returns its token when it was held for `kind`. */
export function takeLinkToken(kind: LinkTokenKind): string | null {
  const current = held
  held = null
  return current?.kind === kind ? current.token : null
}

/**
 * Empties the slot only when it holds a token for `kind`, so leaving one confirm page never
 * discards a token just held for another kind of link.
 */
export function dropLinkToken(kind: LinkTokenKind): void {
  if (held?.kind === kind) {
    held = null
  }
}

/** True when the slot holds a token for `kind`. The slot is left as it is. */
export function holdsLinkToken(kind: LinkTokenKind): boolean {
  return held?.kind === kind
}
