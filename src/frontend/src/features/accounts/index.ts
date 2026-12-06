import type { NavigationGuardWithThis, RouteRecordRaw } from 'vue-router'

import { isSafeReturnPath, type LinkTokenKind } from '@/api'
import type { FeatureManifest } from '@/shared/featureManifest'
import { holdLinkToken } from '@/shared/linkTokenHolder'

/**
 * An in-app navigation to a link-token route moves the token into the in-memory holder and
 * replaces itself with the token-free confirm route before any session guard runs. Cold loads
 * never reach this: `main.ts` strips the token first.
 */
function holdTokenThenConfirm(
  kind: LinkTokenKind,
  confirmName: string,
): NavigationGuardWithThis<undefined> {
  return (to) => {
    const token = to.params['token']
    holdLinkToken(kind, typeof token === 'string' ? token : '')
    return { name: confirmName, replace: true }
  }
}

const confirmMagicLink = () => import('./MagicLinkConfirmView.vue')
const confirmEmailChange = () => import('./EmailChangeConfirmView.vue')
const confirmExternalApproval = () => import('./ExternalApprovalConfirmView.vue')

/**
 * Lazy account routes. The app layer collects these; the views and their code load only when an
 * account route is visited. Token routes carry `meta.linkToken` so return-path checks can refuse
 * them by the route name the router resolves; they never render. Confirm routes name the token
 * kind they consume in `meta.heldLinkToken`, so leaving one drops a token its view never took.
 */
export const accountRoutes: RouteRecordRaw[] = [
  {
    path: '/users/log-in',
    name: 'log-in',
    component: () => import('./LogInView.vue'),
    meta: { title: 'Sign In' },
  },
  {
    path: '/users/check-email',
    name: 'check-email',
    component: () => import('./CheckEmailView.vue'),
    meta: { title: 'Check Your Email' },
  },
  {
    path: '/users/log-in/confirm',
    name: 'magic-link-confirm',
    component: confirmMagicLink,
    meta: { title: 'Confirm Sign-In', heldLinkToken: 'magic-link' },
  },
  {
    path: '/users/log-in/:token',
    name: 'magic-link',
    component: confirmMagicLink,
    beforeEnter: holdTokenThenConfirm('magic-link', 'magic-link-confirm'),
    meta: { linkToken: true },
  },
  {
    path: '/users/register',
    name: 'register',
    // Registration is unified access; a safe return path survives the move (string rules,
    // which already refuse every link-token route).
    redirect: (to) => {
      const returnUrl = to.query['returnUrl']
      return { name: 'log-in', query: isSafeReturnPath(returnUrl) ? { returnUrl } : {} }
    },
  },
  // Settings and email-change confirmation need a sign-in from the last ten minutes. The
  // confirm page never returns to itself after sign-in, because its token cannot come back: it
  // returns to settings and asks the user to reopen the link, dropping the token unconsumed.
  {
    path: '/users/settings',
    name: 'settings',
    component: () => import('./SettingsView.vue'),
    meta: { title: 'Account Settings', requiresSession: true, requiresRecentAuthentication: true },
  },
  {
    path: '/users/settings/confirm-email',
    name: 'email-change-confirm',
    component: confirmEmailChange,
    meta: {
      title: 'Confirm Email Change',
      navSection: 'settings',
      requiresSession: true,
      requiresRecentAuthentication: true,
      heldLinkToken: 'email-change',
      reopenLinkReturnPath: '/users/settings',
    },
  },
  {
    path: '/users/settings/confirm-email/:token',
    name: 'email-change',
    component: confirmEmailChange,
    beforeEnter: holdTokenThenConfirm('email-change', 'email-change-confirm'),
    meta: { linkToken: true },
  },
  // External-identity approval: the email owner approves an external sign-in. It needs no
  // session, because approving signs the owner in, so it never goes to reauthentication.
  {
    path: '/users/external-identities/confirm',
    name: 'external-approval-confirm',
    component: confirmExternalApproval,
    meta: { title: 'Approve External Sign-In', heldLinkToken: 'external-approval' },
  },
  {
    path: '/users/external-identities/confirm/:token',
    name: 'external-approval',
    component: confirmExternalApproval,
    beforeEnter: holdTokenThenConfirm('external-approval', 'external-approval-confirm'),
    meta: { linkToken: true },
  },
]

/** This feature's routes and navigation entries, collected by `src/app/features.ts`. */
export const feature: FeatureManifest = {
  routes: accountRoutes,
  nav: [{ label: 'Settings', to: { name: 'settings' }, visibility: 'signedIn', placement: 'menu', order: 50 }],
}
