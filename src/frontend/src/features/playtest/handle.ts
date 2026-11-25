/**
 * The playtest handle in Session Storage: the one entry `grimoire:playtest`, JSON with exactly
 * the route's `deckId` and the opaque `sessionId`. It lets a reload resume a live session. It is
 * a lookup key the server checks against the signed-in owner, never a credential, and it never
 * appears in a URL, Local Storage, IndexedDB, or a log. Session Storage is per tab, so a second
 * tab starts at setup. Storage can be unavailable (a private window, blocked site data); every
 * access is guarded, and without storage a reload simply starts at setup.
 */
export const playtestStorageKey = 'grimoire:playtest'

export interface PlaytestHandle {
  deckId: string
  sessionId: string
}

const deckIdPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu
const sessionIdPattern = /^[A-Za-z0-9_-]{22}$/u

function isHandle(value: unknown): value is PlaytestHandle {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return false
  }
  const keys = Object.keys(value).sort()
  const { deckId, sessionId } = value as Record<string, unknown>
  return (
    keys.length === 2 &&
    keys[0] === 'deckId' &&
    keys[1] === 'sessionId' &&
    typeof deckId === 'string' &&
    deckIdPattern.test(deckId) &&
    typeof sessionId === 'string' &&
    sessionIdPattern.test(sessionId)
  )
}

function storage(): Storage | null {
  try {
    return globalThis.sessionStorage
  } catch {
    return null
  }
}

/** The stored handle, or `null`. An unreadable or malformed entry is removed. */
export function readHandle(): PlaytestHandle | null {
  const store = storage()
  try {
    const raw = store?.getItem(playtestStorageKey) ?? null
    if (raw === null) {
      return null
    }
    const parsed: unknown = JSON.parse(raw)
    if (isHandle(parsed)) {
      return { deckId: parsed.deckId, sessionId: parsed.sessionId }
    }
  } catch {
    // Unparseable: fall through and remove it.
  }
  removeHandle()
  return null
}

/** Stores the handle of a started session, replacing any other. */
export function writeHandle(handle: PlaytestHandle): void {
  try {
    storage()?.setItem(playtestStorageKey, JSON.stringify({ deckId: handle.deckId, sessionId: handle.sessionId }))
  } catch {
    // Without storage the session still runs; a reload starts at setup.
  }
}

/** Removes the entry. */
export function removeHandle(): void {
  try {
    storage()?.removeItem(playtestStorageKey)
  } catch {
    // Nothing to remove.
  }
}
