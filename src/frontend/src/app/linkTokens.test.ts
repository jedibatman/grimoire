/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, render, screen } from '@testing-library/vue'
import { afterEach, describe, expect, it } from 'vitest'
import { createMemoryHistory, createWebHistory, type RouteLocationNormalized, type RouterHistory } from 'vue-router'

import { matchLinkTokenPath } from '@/api'
import { holdLinkToken, takeLinkToken } from '@/shared/linkTokenHolder'
import { returnUrlQuery } from '@/shared/returnNavigation'

import AppShell from './AppShell.vue'
import { stripColdLoadLinkToken } from './linkTokens'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

const vectorsSource = readFileSync(resolve(import.meta.dirname, '../../../../tests/Fixtures/return-path-vectors.json'), 'utf8')
const sharedVectors = JSON.parse(vectorsSource) as {
  vectors: Array<{ value: string; accepted: boolean; linkTokenPath: boolean }>
}

const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['collection', 'email-change-confirm', 'external-approval-confirm', 'home', 'log-in', 'magic-link-confirm', 'settings'])
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  takeLinkToken('magic-link')
})

function queryClient() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } })
}

function webRouter(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  return createAppRouter(history, queryClient())
}

/** Every token-bearing surface of a route location, as text. */
function visible(location: RouteLocationNormalized): string {
  return JSON.stringify({
    fullPath: location.fullPath,
    path: location.path,
    params: location.params,
    query: location.query,
    hash: location.hash,
    redirectedFrom: location.redirectedFrom?.fullPath ?? null,
  })
}

const token = 'tok_Sample-Token_value'

describe('cold-load link-token strip', () => {
  it.each([
    ['/users/log-in/', 'magic-link', '/users/log-in/confirm'],
    ['/users/settings/confirm-email/', 'email-change', '/users/settings/confirm-email'],
    ['/users/external-identities/confirm/', 'external-approval', '/users/external-identities/confirm'],
  ] as const)('moves the token from %s into the holder before the router exists', (prefix, kind, confirmPath) => {
    window.history.replaceState(null, '', `${prefix}${token}?utm=x#frag`)

    expect(stripColdLoadLinkToken()).toBe(true)

    expect(`${window.location.pathname}${window.location.search}${window.location.hash}`).toBe(confirmPath)
    expect(takeLinkToken(kind)).toBe(token)
    expect(takeLinkToken(kind)).toBeNull()
  })

  it('leaves token-free paths and the confirm route alone', () => {
    for (const path of ['/', '/catalog?q=x', '/users/log-in', '/users/log-in/confirm', '/users/LOG-IN/Confirm/']) {
      window.history.replaceState(null, '', path)
      expect(stripColdLoadLinkToken(), path).toBe(false)
      expect(`${window.location.pathname}${window.location.search}`).toBe(path)
    }
  })

  it('keeps the history state it found', () => {
    window.history.replaceState({ kept: true }, '', `/users/log-in/${token}`)
    stripColdLoadLinkToken()
    expect(window.history.state).toEqual({ kept: true })
  })

  it('hands the router a token-free first location, so the guard and currentRoute never see the token', async () => {
    window.history.replaceState(null, '', `/users/log-in/${token}`)
    stripColdLoadLinkToken()
    const router = webRouter(window.location.pathname)
    const seen: string[] = []
    router.beforeEach((to) => {
      seen.push(visible(to))
    })
    router.beforeResolve((to) => {
      seen.push(visible(to))
    })

    render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient: queryClient() }]] } })
    await router.isReady()

    expect(router.currentRoute.value.name).toBe('magic-link-confirm')
    expect(seen.join('\n')).not.toContain(token)
    expect(visible(router.currentRoute.value)).not.toContain(token)
    expect(JSON.stringify(window.history.state)).not.toContain(token)
    expect(await screen.findByRole('button', { name: 'Keep me signed in on this device' })).toBeTruthy()
  })
})

describe('in-app navigation to a token route', () => {
  it('holds the token and replaces itself with the confirm route before the session guard', async () => {
    const router = webRouter('/')
    const seen: string[] = []
    router.beforeResolve((to) => {
      seen.push(visible(to))
    })
    // Not installed in an app, so start the first navigation by hand.
    await router.push('/')
    const lengthBefore = window.history.length

    await router.push(`/users/log-in/${token}`)

    const current = router.currentRoute.value
    expect(current.name).toBe('magic-link-confirm')
    expect(current.redirectedFrom).toBeUndefined()
    expect(visible(current)).not.toContain(token)
    expect(seen.join('\n')).not.toContain(token)
    expect(window.location.pathname).toBe('/users/log-in/confirm')
    expect(JSON.stringify(window.history.state)).not.toContain(token)
    // `replace: true`: no history entry was added for the token route.
    expect(window.history.length).toBe(lengthBefore)
    expect(takeLinkToken('magic-link')).toBe(token)
  })

  it('never offers a token route as a returnUrl', () => {
    const router = webRouter('/')
    for (const path of [
      `/users/log-in/${token}`,
      `/USERS/Log-In/${token}/`,
      `/users/settings/confirm-email/${token}`,
      `/users/external-identities/confirm/${token}`,
    ]) {
      expect(returnUrlQuery(router, path), path).toEqual({})
    }
    expect(returnUrlQuery(router, '/catalog?q=bolt')).toEqual({ returnUrl: '/catalog?q=bolt' })
  })
})

/**
 * "The main.ts strip and router.resolve() agree" is defined on outcomes, not on resolve() alone.
 * The decode-first string matcher (the server's rule) is authoritative for the strip and for
 * return-path refusal; refusal by the resolved route name is a second layer. For a vector with
 * an encoded static segment, such as `/users/log%2Din/x`, Vue Router matches the raw path and
 * resolve() alone yields not-found, but the cold-load strip catches the vector before the router
 * sees it, so the outcomes still agree: no token in currentRoute, history, or any returnUrl, and
 * every token-route vector is stripped or refused.
 *
 * Driven by the vectors shared with the server, plus local shapes for `%2F` inside a token.
 */
const agreementVectors: ReadonlyArray<{ value: string; accepted: boolean; linkTokenPath: boolean }> = [
  ...sharedVectors.vectors,
  { value: '/users/log-in/a%2Fb', accepted: false, linkTokenPath: true },
  { value: '/users/log-in/a/b', accepted: true, linkTokenPath: false },
]

/** Values a browser can hold as a same-origin path, so a cold load can start from them. */
function loadable(value: string): boolean {
  const control = [...value].some((character) => (character.codePointAt(0) ?? 0) <= 0x1f || character === '\u007f')
  return value.startsWith('/') && !value.startsWith('//') && !value.includes('\\') && !control
}

describe('strip and router agreement on outcomes', () => {
  it.each(agreementVectors)('$value', async ({ value, accepted, linkTokenPath }) => {
    // Refusal: the string matcher is authoritative, the route name a second layer.
    const nameRouter = createAppRouter(createMemoryHistory(), queryClient())
    const match = matchLinkTokenPath(value)
    expect(match !== null, 'string matcher').toBe(linkTokenPath)
    expect(returnUrlQuery(nameRouter, value), 'returnUrl').toEqual(accepted ? { returnUrl: value } : {})
    if (loadable(value) && nameRouter.resolve(value).matched.some((record) => record.meta['linkToken'] === true)) {
      // Whenever the router names a token route, the string matcher must too.
      expect(linkTokenPath, 'router names a token route').toBe(true)
    }
    if (!loadable(value)) {
      return
    }

    // Cold load: the strip runs first, then the router reads the location.
    window.history.replaceState(null, '', value)
    expect(stripColdLoadLinkToken(), 'stripped').toBe(linkTokenPath)
    const router = webRouter(`${window.location.pathname}${window.location.search}${window.location.hash}`)
    await router.push(`${window.location.pathname}${window.location.search}${window.location.hash}`)

    if (match !== null) {
      const current = router.currentRoute.value
      expect(`${window.location.pathname}${window.location.search}${window.location.hash}`).toBe(match.confirmPath)
      expect(current.fullPath).toBe(match.confirmPath)
      expect(current.redirectedFrom).toBeUndefined()
      expect(current.name).toMatch(/-confirm$/)
      // History state holds only confirm-route paths (a token spelled `confirm` is one of them).
      const statePaths = JSON.stringify(window.history.state).replaceAll(match.confirmPath, '')
      expect(statePaths).not.toContain(match.token)
      expect(takeLinkToken(match.kind)).toBe(match.token)
    }
  })
})

describe('link-token holder', () => {
  it('is single-use and keyed by link kind', () => {
    holdLinkToken('magic-link', 'a')
    expect(takeLinkToken('email-change')).toBeNull()
    expect(takeLinkToken('magic-link')).toBeNull()
    holdLinkToken('magic-link', 'b')
    expect(takeLinkToken('magic-link')).toBe('b')
    expect(takeLinkToken('magic-link')).toBeNull()
  })
})
