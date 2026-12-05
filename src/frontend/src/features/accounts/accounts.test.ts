import { QueryClient } from '@tanstack/vue-query'
import { cleanup, render, screen } from '@testing-library/vue'
import { afterEach, describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter, RouterView, type RouteRecordRaw } from 'vue-router'

import { loadRouteViews } from '@/app/routeViews'
import { holdLinkToken, takeLinkToken } from '@/shared/linkTokenHolder'
import { installSession, sessionQueryKey } from '@/shared/session'

import { accountRoutes } from './index'
import { leaveSettingsNotice, takeSettingsNotice } from './settingsState'

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['check-email', 'external-approval-confirm', 'log-in', 'magic-link-confirm'])
afterEach(() => {
  cleanup()
  takeLinkToken('magic-link')
})

/**
 * Renders an account route on its own. `session: 'anonymous'` seeds a resolved anonymous status;
 * `'unknown'` leaves it unresolved, as on a cold load before the first check returns.
 */
async function renderRoute(path: string, session: 'anonymous' | 'unknown' = 'anonymous') {
  const routes: RouteRecordRaw[] = [
    { path: '/', name: 'workspace', component: { template: '<p />' } },
    ...accountRoutes,
  ]
  const router = createRouter({ history: createMemoryHistory(), routes })
  const queryClient = new QueryClient()
  installSession(router, queryClient)
  if (session === 'anonymous') {
    queryClient.setQueryData(sessionQueryKey, { ok: true, data: { authenticated: false, providers: [] } })
  }
  await router.push(path)
  render(RouterView, { global: { plugins: [router] } })
  await screen.findByRole('heading', { level: 1 })
  return router
}

// The account views' sources. Only the two that sign the reader in raise an action notice; the
// progress messages (checking, approving, signing in, loading, unlinking, opening, sending,
// confirming) and the settings outcomes, which their own status regions show, stay out of the stack.
const viewSources = import.meta.glob<string>('./*.vue', { query: '?raw', import: 'default', eager: true })

describe('action notices in the account views', () => {
  it('are raised only by the two sign-in confirmations, once each', () => {
    const raising = Object.entries(viewSources)
      .map(([file, source]) => [file, source.split('notify(').length - 1] as const)
      .filter(([, count]) => count > 0)

    expect(Object.keys(viewSources)).toHaveLength(6)
    expect(raising).toEqual([
      ['./ExternalApprovalConfirmView.vue', 1],
      ['./MagicLinkConfirmView.vue', 1],
    ])
  })

  it('raises the magic-link notice after the session reset and before following the return path', () => {
    const source = viewSources['./MagicLinkConfirmView.vue'] ?? ''
    const reset = source.indexOf('await resetSession()')
    const raised = source.indexOf("notify({ tone: 'success', text: 'You are signed in.' })")
    const followed = source.indexOf('await followNext(')

    expect(reset).toBeGreaterThan(-1)
    expect(raised).toBeGreaterThan(reset)
    expect(followed).toBeGreaterThan(raised)
  })
})

describe('account routes', () => {
  it('redirects /users/register to unified access', async () => {
    const router = createRouter({ history: createMemoryHistory(), routes: accountRoutes })
    await router.push('/users/register')
    expect(router.currentRoute.value.name).toBe('log-in')
    expect(router.currentRoute.value.query).toEqual({})
  })

  it.each([
    ['/catalog?q=bolt', { returnUrl: '/catalog?q=bolt' }],
    ['/users/log-in/abc123', {}],
    ['//evil.example', {}],
    ['/openid%2Fauthorize', {}],
  ])('keeps only a safe return path through the registration redirect: %s', async (returnUrl, query) => {
    const router = createRouter({ history: createMemoryHistory(), routes: accountRoutes })
    await router.push({ path: '/users/register', query: { returnUrl } })
    expect(router.currentRoute.value.name).toBe('log-in')
    expect(router.currentRoute.value.query).toEqual(query)
  })

  it('shows the reopen message when the confirm page has no held token', async () => {
    await renderRoute('/users/log-in/confirm')

    const alert = screen.getByRole('alert')
    expect(alert.textContent?.trim()).toBe('This link is no longer available here. Reopen it from your email.')
    expect(screen.queryByRole('button')).toBeNull()
    expect(screen.getByRole('heading', { level: 1 }).getAttribute('tabindex')).toBe('-1')
  })

  it('takes a held token once, so a second visit shows the reopen message', async () => {
    holdLinkToken('magic-link', 'abc')
    await renderRoute('/users/log-in/confirm')
    expect(screen.getByRole('button', { name: 'Keep me signed in on this device' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sign in only this time' })).toBeTruthy()
    cleanup()

    await renderRoute('/users/log-in/confirm')
    expect(screen.getByRole('alert')).toBeTruthy()
  })

  it('offers no form or choice until session status resolves', async () => {
    holdLinkToken('magic-link', 'abc')
    await renderRoute('/users/log-in/confirm', 'unknown')
    expect(screen.queryByRole('button')).toBeNull()
    expect(screen.getByText('Checking whether this browser is signed in…')).toBeTruthy()
    cleanup()

    await renderRoute('/users/log-in', 'unknown')
    expect(screen.getByRole('heading', { level: 1 }).textContent?.trim()).toBe('Checking Your Session')
    expect(screen.queryByLabelText('Email')).toBeNull()
    expect(screen.queryByRole('button')).toBeNull()
  })

  it.each(['/users/log-in', '/users/check-email', '/users/log-in/confirm', '/users/external-identities/confirm'])(
    '%s has a focusable level-one heading',
    async (path) => {
      await renderRoute(path)
      expect(screen.getByRole('heading', { level: 1 }).getAttribute('tabindex')).toBe('-1')
    },
  )
})

describe('settings notice', () => {
  const signedIn = (userId: string) => ({
    ok: true,
    data: { authenticated: true, userId, email: null, recentAuthenticationDeadline: null, providers: [] },
  })

  it('is shown once, and never reaches another user', () => {
    const router = createRouter({ history: createMemoryHistory(), routes: accountRoutes })
    const queryClient = new QueryClient()
    installSession(router, queryClient)
    queryClient.setQueryData(sessionQueryKey, signedIn('user-a'))

    leaveSettingsNotice('Email changed successfully.')
    // The same user, checked again: the message still waits for the settings page.
    queryClient.setQueryData(sessionQueryKey, signedIn('user-a'))
    expect(takeSettingsNotice()).toBe('Email changed successfully.')
    expect(takeSettingsNotice()).toBeNull()

    leaveSettingsNotice('Email changed successfully.')
    // Another tab signed this browser in as someone else.
    queryClient.setQueryData(sessionQueryKey, signedIn('user-b'))
    expect(takeSettingsNotice()).toBeNull()
  })
})
