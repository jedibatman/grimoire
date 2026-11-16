import type { Query, QueryClient } from '@tanstack/vue-query'
import { readonly, ref, shallowRef } from 'vue'
import type { Router } from 'vue-router'

import {
  forgetAntiforgeryToken,
  getAccountSession,
  onPrincipalChanged,
  onSessionExpired,
  setExpectedUser,
  signOutSession,
  type AccountSession,
  type ApiOutcome,
  type ApiProblem,
} from '@/api'

import { announce } from './announcer'
import { followNext, signInRedirect } from './returnNavigation'
import { hasUnsavedWork } from './unsavedWork'

export type SessionOutcome = ApiOutcome<AccountSession>

/** The one fixed key for session status; user changes are found by comparing results, not keys. */
export const sessionQueryKey = ['account', 'session'] as const

/**
 * Session status never goes stale by time. It is refetched on purpose: on sign-in and sign-out,
 * on window focus, on `pageshow` from the back-forward cache, after a session-expired signal,
 * after a principal-changed problem, and when a cached result was a problem.
 */
export function sessionQuery() {
  return {
    queryKey: sessionQueryKey,
    queryFn: ({ signal }: { signal: AbortSignal }) => getAccountSession({ signal }),
    staleTime: Infinity,
  }
}

const networkOutcome: SessionOutcome = {
  ok: false,
  problem: { kind: 'network', status: null, title: null, traceId: null },
}

type ChangeCause = 'observed' | 'principal-changed'

interface SessionController {
  router: Router
  queryClient: QueryClient
  /** The user id of the last result: `null` when anonymous, `undefined` before a baseline. */
  knownUserId: string | null | undefined
  /** Why the next detected user change happened, for its announcement. */
  cause: ChangeCause
}

let active: SessionController | null = null
const latest = shallowRef<SessionOutcome | undefined>(undefined)
const checkProblem = shallowRef<ApiProblem | null>(null)
const generation = ref(0)

/**
 * The session outcome views render from: `undefined` until the first check resolves, then the
 * latest good status. A failed recheck keeps the last good status (see `sessionCheckProblem`);
 * a problem replaces it only when there was no good status yet.
 */
export const currentSession = readonly(latest)

/** A failed recheck while a good status is shown: rendered inline, never replacing the view. */
export const sessionCheckProblem = readonly(checkProblem)

/** Bumped when the signed-in user changes, so the shell remounts the current view. */
export const sessionViewGeneration = readonly(generation)

function isSessionQuery(query: Query): boolean {
  return query.queryKey.length === sessionQueryKey.length && query.queryKey.every((part, index) => part === sessionQueryKey[index])
}

async function fetchSession(controller: SessionController, staleTime: number): Promise<SessionOutcome> {
  try {
    return await controller.queryClient.fetchQuery({ ...sessionQuery(), staleTime })
  } catch {
    // Only an abort rejects; report it as an unreachable server rather than rejecting the guard.
    return networkOutcome
  }
}

/**
 * Whether a user change drops unsaved work: a refused submit (`principal-changed`), or a view
 * that holds edits it never saved. Read before the view is left or remounted.
 */
function dropsUnsavedWork(cause: ChangeCause): boolean {
  return cause === 'principal-changed' || hasUnsavedWork()
}

function changeMessage(unsaved: boolean, previous: string | null, session: AccountSession): string {
  if (!session.authenticated) {
    // The client cannot tell a sign-out elsewhere from an expired session, so it says neither.
    return unsaved ? "You're no longer signed in, so nothing was saved." : "You're no longer signed in."
  }
  if (previous === null) {
    return 'You are signed in. This page now shows your account.'
  }
  return unsaved
    ? 'Your account changed in another tab, so nothing was saved. This page now shows the current account.'
    : 'The signed-in account changed in another tab. This page now shows the current account.'
}

const userStateListeners = new Set<() => void>()

/**
 * Registers in-memory state that belongs to the signed-in user outside the query cache (such as
 * a message waiting for the settings page), to be cleared with that cache whenever the user
 * changes, signs in, or signs out. Returns the unsubscribe function.
 */
export function onUserStateDropped(listener: () => void): () => void {
  userStateListeners.add(listener)
  return () => userStateListeners.delete(listener)
}

function dropUserMemory(): void {
  for (const listener of [...userStateListeners]) {
    listener()
  }
}

/** Nothing cached survives a user change, and the antiforgery token was bound to the old user. */
function dropUserState(controller: SessionController, session: SessionOutcome | undefined): void {
  controller.queryClient.clear()
  forgetAntiforgeryToken()
  dropUserMemory()
  if (session !== undefined) {
    controller.queryClient.setQueryData(sessionQueryKey, session)
  }
}

/**
 * Anonymous on a route that needs a session: go to sign-in. The sign-in page's own status says
 * why, including that nothing was saved when `unsaved`, so nothing is announced here as well.
 * Resolves false when no redirect was needed.
 */
async function leaveProtectedRoute(
  controller: SessionController,
  session: AccountSession,
  unsaved: boolean,
): Promise<boolean> {
  const { router } = controller
  const route = router.currentRoute.value
  if (session.authenticated || route.meta['requiresSession'] !== true) {
    return false
  }
  await router.replace(signInRedirect(router, route, unsaved ? 'session-expired-unsaved' : 'session-expired'))
  return true
}

async function handleUserChange(
  controller: SessionController,
  previous: string | null,
  session: AccountSession,
  cause: ChangeCause,
): Promise<void> {
  const { router } = controller
  const unsaved = dropsUnsavedWork(cause)
  dropUserState(controller, { ok: true, data: session })

  const route = router.currentRoute.value
  if (session.authenticated && route.name === 'check-email') {
    // A link opened in another tab signed this browser in; leave the check-email state.
    void announce('You are signed in.')
    await followNext(router, route.query['returnUrl'])
    return
  }
  if (await leaveProtectedRoute(controller, session, unsaved)) {
    return
  }
  void announce(changeMessage(unsaved, previous, session))
  generation.value += 1
}

function observe(controller: SessionController, outcome: SessionOutcome | undefined): void {
  if (active !== controller || outcome === undefined) {
    return
  }
  if (!outcome.ok) {
    if (latest.value?.ok === true) {
      // Keep the page and the last good status; say so once, and offer a recheck inline. A
      // principal-changed check announces its own failure, which also says nothing was saved.
      if (checkProblem.value === null && controller.cause !== 'principal-changed') {
        void announce('Grimoire could not confirm your session. This page is unchanged; check again to retry.')
      }
      checkProblem.value = outcome.problem
    } else {
      latest.value = outcome
    }
    return
  }
  checkProblem.value = null
  latest.value = outcome
  const userId = outcome.data.authenticated ? outcome.data.userId : null
  setExpectedUser(userId)
  const previous = controller.knownUserId
  controller.knownUserId = userId
  if (previous !== undefined && previous !== userId) {
    void handleUserChange(controller, previous, outcome.data, controller.cause)
  }
}

/**
 * Wires session status to the router and query client. Called once by `createAppRouter`; a later
 * call (a second router in tests) replaces the earlier wiring.
 */
export function installSession(router: Router, queryClient: QueryClient): void {
  const controller: SessionController = { router, queryClient, knownUserId: undefined, cause: 'observed' }
  active = controller
  latest.value = undefined
  checkProblem.value = null
  setExpectedUser(null)

  queryClient.getQueryCache().subscribe((event) => {
    if (event.type === 'updated' && event.action.type === 'success' && isSessionQuery(event.query)) {
      observe(controller, event.query.state.data as SessionOutcome | undefined)
    }
  })
  const refetch = () => {
    if (active === controller) {
      void fetchSession(controller, 0)
    }
  }
  onSessionExpired(refetch)
  onPrincipalChanged(() => {
    if (active === controller) {
      void reportPrincipalChanged()
    }
  })
  window.addEventListener('focus', refetch)
  window.addEventListener('pageshow', (event) => {
    if (event.persisted) {
      refetch()
    }
  })
}

function controller(): SessionController {
  if (active === null) {
    throw new Error('Session handling is not installed; create the app router first.')
  }
  return active
}

/**
 * Whether a signed-in session passes the ten-minute recency check, by the deadline its status
 * reported. The deadline is measured from the server's clock (see `AccountSession`), so a browser
 * clock that runs ahead or behind cannot lock the user out. An unknown deadline counts as recent:
 * the server's own check on every settings call still decides, and its
 * `reauthentication-required` problem leads to sign-in.
 */
export function isRecentlyAuthenticated(session: AccountSession, now: number = Date.now()): boolean {
  if (!session.authenticated) {
    return false
  }
  return session.recentAuthenticationDeadline === null || session.recentAuthenticationDeadline > now
}

/** The session status the guard decides on: cached when known, fetched again after a problem. */
export async function ensureSession(): Promise<SessionOutcome> {
  const current = controller()
  const cached = current.queryClient.getQueryData<SessionOutcome>(sessionQueryKey)
  return fetchSession(current, cached?.ok === true ? Infinity : 0)
}

/** Fetches session status now, for a retry or after a signal. */
export function refreshSession(): Promise<SessionOutcome> {
  return fetchSession(controller(), 0)
}

/**
 * After this browser signs in or out: clear every cached query, drop the antiforgery token, and
 * fetch session status as a new baseline (so the change itself is not announced as a switch).
 * Views show their pending state until it resolves.
 */
export async function resetSession(): Promise<SessionOutcome> {
  const current = controller()
  current.knownUserId = undefined
  latest.value = undefined
  checkProblem.value = null
  current.queryClient.clear()
  forgetAntiforgeryToken()
  dropUserMemory()
  return fetchSession(current, 0)
}

let principalCheck: Promise<void> | null = null

/**
 * A `principal-changed` problem: the request was made for a user who is no longer the browser's
 * user, and the server applied nothing. Raised by the transport for every such response;
 * responses that arrive while a check runs share it, so they announce and remount once.
 *
 * Refetch session status. A detected change remounts or redirects through the usual user-change
 * handling, saying nothing was saved. Otherwise (no earlier status to compare with, the switch
 * raced the refetch, or the refetch failed) still drop cached state and remount or redirect, so
 * no open form survives, and say which: the account changed, or the session could not be
 * confirmed.
 */
export function reportPrincipalChanged(): Promise<void> {
  principalCheck ??= checkPrincipal().finally(() => {
    principalCheck = null
  })
  return principalCheck
}

async function checkPrincipal(): Promise<void> {
  const current = controller()
  const before = current.knownUserId
  current.cause = 'principal-changed'
  let outcome: SessionOutcome
  try {
    outcome = await fetchSession(current, 0)
  } finally {
    current.cause = 'observed'
  }
  if (active !== current || (before !== undefined && current.knownUserId !== before)) {
    // Replaced, or the user-change handling already ran.
    return
  }
  // After a failed check the cache stays empty, so the next guard asks again; re-seeding the last
  // good status would also clear the inline check problem.
  dropUserState(current, outcome.ok ? outcome : undefined)
  if (!outcome.ok) {
    void announce('Grimoire could not confirm your session, so nothing was saved. Check again to retry.')
  } else if (!outcome.data.authenticated && current.router.currentRoute.value.meta['requiresSession'] === true) {
    // Anonymous on a session-only route with no detected change means no status had succeeded,
    // so the shell shows its unavailable state; the shell takes it to sign-in.
    return
  } else {
    void announce('Your account changed in another tab, so nothing was saved. Check the page and try again.')
  }
  generation.value += 1
}

/** Signs this browser out and returns to sign-in. Resolves false when sign-out failed. */
export async function signOut(): Promise<boolean> {
  const current = controller()
  void announce('Signing out…')
  const outcome = await signOutSession()
  if (!outcome.ok) {
    void announce('Sign-out did not complete. Try again.')
    return false
  }
  await resetSession()
  void announce('You are signed out.')
  await current.router.replace({ name: 'log-in' })
  return true
}
