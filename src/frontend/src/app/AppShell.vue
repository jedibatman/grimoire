<script setup lang="ts">
import { computed, defineAsyncComponent, onBeforeUnmount, onMounted, provide, ref, shallowRef, watch } from 'vue'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'

import type { ApiProblem } from '@/api'
import { apiDocsNavOrder, featureNav } from '@/app/features'
import NoticeStack from '@/app/NoticeStack.vue'
import SessionUnavailable from '@/app/SessionUnavailable.vue'
import ThemeControl from '@/app/ThemeControl.vue'
import emblem from '@/assets/brand/grimoire-emblem.png'
import { loadCatalogListBanner, loadCatalogListContext, loadCatalogPrintAction } from '@/features/collection'
import { announce, announcement } from '@/shared/announcer'
import {
  catalogListBannerSlotKey,
  catalogListContextSlotKey,
  catalogPrintActionSlotKey,
  catalogUrlContextKey,
} from '@/shared/catalogExtensions'
import { collectionUrlContext } from '@/shared/collectionUrlContext'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { dropHeldLinkToken, signInRedirect } from '@/shared/returnNavigation'
import {
  currentSession,
  ensureSession,
  refreshSession,
  sessionCheckProblem,
  sessionViewGeneration,
  signOut,
} from '@/shared/session'

const route = useRoute()
const router = useRouter()

// The catalog canonicalizes its address on mount, so its URL context is provided synchronously.
provide(catalogUrlContextKey, collectionUrlContext)
// The collection's catalog controls load with the collection chunk, only when a catalog page
// renders them.
provide(catalogListContextSlotKey, defineAsyncComponent(loadCatalogListContext))
provide(catalogListBannerSlotKey, defineAsyncComponent(loadCatalogListBanner))
provide(catalogPrintActionSlotKey, defineAsyncComponent(loadCatalogPrintAction))

const signedIn = computed(() => currentSession.value?.ok === true && currentSession.value.data.authenticated)
// Only routes the user: the server authorizes every analytics call.
const analytics = computed(
  () =>
    currentSession.value?.ok === true && currentSession.value.data.authenticated && currentSession.value.data.hasAnalyticsCapability,
)
// Only routes the user: the server authorizes every admin call.
const administrator = computed(
  () => currentSession.value?.ok === true && currentSession.value.data.authenticated && currentSession.value.data.isAdministrator,
)

// The features' navigation entries this user sees, by order then route name, split around the
// shell's API Docs link.
const visibleNav = computed(() =>
  featureNav.filter((entry) => {
    switch (entry.visibility) {
      case 'always':
        return true
      case 'signedIn':
        return signedIn.value
      case 'analytics':
        return analytics.value
      case 'administrator':
        return administrator.value
    }
  }),
)
const navBeforeApiDocs = computed(() => visibleNav.value.filter((entry) => entry.order < apiDocsNavOrder))
const navAfterApiDocs = computed(() => visibleNav.value.filter((entry) => entry.order >= apiDocsNavOrder))

// A route that needs a session, while session status is a problem and no good status was ever
// shown: the unavailable state replaces the view (the guard lets the navigation through rather
// than redirect on a guess). A failed recheck after a good status is `sessionCheckProblem`
// instead, shown inline above the still-mounted view.
const sessionProblem = computed(() => {
  const session = currentSession.value
  return route.meta['requiresSession'] === true && session !== undefined && !session.ok ? session.problem : null
})

// When a retry finds this browser signed out, the unavailable state stays until its redirect to
// sign-in leaves the route, so the protected view never mounts (and never fetches) in between.
const heldProblem = shallowRef<ApiProblem | null>(null)
watch(
  sessionProblem,
  (problem) => {
    if (problem !== null) {
      heldProblem.value = problem
    }
  },
  { immediate: true, flush: 'sync' },
)
const anonymousOnProtectedRoute = computed(
  () =>
    route.meta['requiresSession'] === true &&
    currentSession.value?.ok === true &&
    !currentSession.value.data.authenticated,
)
const unavailableProblem = computed(
  () => sessionProblem.value ?? (anonymousOnProtectedRoute.value ? heldProblem.value : null),
)
watch(unavailableProblem, (problem) => {
  if (problem === null) {
    heldProblem.value = null
  } else {
    // The unavailable state replaces a link confirm page before its view takes the token: drop
    // it unconsumed, so a retry shows the reopen message rather than a token kept in memory.
    dropHeldLinkToken(route)
  }
})
// The held state resolved to signed out, from Try Again or a focus or pageshow recheck: go to
// sign-in, as the guard would have. The route change moves focus to the sign-in heading.
watch(
  () => sessionProblem.value === null && heldProblem.value !== null && anonymousOnProtectedRoute.value,
  async (signedOutWhileHeld) => {
    if (signedOutWhileHeld) {
      await router.replace(signInRedirect(router, route, 'sign-in-required'))
    }
  },
)

// Public routes skip the guard; the header and account views still need to know who is here.
onMounted(() => {
  void ensureSession()
})

const header = ref<HTMLElement | null>(null)
const main = ref<HTMLElement | null>(null)

/** The current view's focusable heading, or the main landmark. */
function viewHeading(): HTMLElement | null {
  return main.value?.querySelector<HTMLElement>('h1[tabindex="-1"]') ?? main.value
}

// Retry and Check Again buttons leave with the problem they report, a remount for a new user
// replaces whatever had focus in the view, and Sign Out leaves with the session: send focus to
// the view's heading instead of the page body.
useFocusRecovery(
  () => [unavailableProblem.value, sessionCheckProblem.value, sessionViewGeneration.value],
  main,
  viewHeading,
)
useFocusRecovery(signedIn, header, viewHeading)

// The sticky header wraps onto more lines at middle widths. Its measured height drives the
// page's scroll padding (styles.css), so a control focused by keyboard scrolls clear of it
// instead of under it (WCAG 2.4.11).
const headerBlockSize = '--header-block-size'
let headerObserver: ResizeObserver | undefined
onMounted(() => {
  const element = header.value
  if (element === null || typeof ResizeObserver === 'undefined') {
    return
  }
  headerObserver = new ResizeObserver(() => {
    document.documentElement.style.setProperty(headerBlockSize, `${String(Math.ceil(element.getBoundingClientRect().height))}px`)
  })
  headerObserver.observe(element)
})
onBeforeUnmount(() => {
  headerObserver?.disconnect()
  document.documentElement.style.removeProperty(headerBlockSize)
})

const signingOut = ref(false)

async function onSignOut(): Promise<void> {
  if (signingOut.value) {
    return
  }
  signingOut.value = true
  try {
    await signOut()
  } finally {
    signingOut.value = false
  }
}

const rechecking = ref(false)

async function recheck(): Promise<void> {
  if (rechecking.value) {
    return
  }
  rechecking.value = true
  void announce('Checking your session…')
  try {
    const outcome = await refreshSession()
    if (!outcome.ok) {
      void announce('Still unable to confirm your session. Try again in a moment.')
    }
  } finally {
    rechecking.value = false
  }
}
</script>

<template>
  <a
    class="skip-link"
    href="#main-content"
  >Skip To Main Content</a>

  <div class="app-shell">
    <header
      ref="header"
      class="site-header"
    >
      <RouterLink
        class="brand"
        :to="{ name: 'home' }"
      >
        <img
          class="brand-mark"
          :src="emblem"
          alt=""
          width="32"
          height="32"
        >
        <span>Grimoire</span>
      </RouterLink>

      <nav aria-label="Primary Navigation">
        <RouterLink
          v-for="entry in navBeforeApiDocs"
          :key="entry.to.name"
          :to="entry.to"
        >
          {{ entry.label }}
        </RouterLink>
        <!-- The server hosts the documentation page, so this link leaves the app. -->
        <a href="/api/docs">API Docs</a>
        <RouterLink
          v-for="entry in navAfterApiDocs"
          :key="entry.to.name"
          :to="entry.to"
        >
          {{ entry.label }}
        </RouterLink>
      </nav>

      <div class="site-account">
        <ThemeControl />
        <button
          v-if="signedIn"
          type="button"
          class="button button-secondary"
          :aria-disabled="signingOut ? 'true' : undefined"
          @click="onSignOut"
        >
          Sign Out
        </button>
        <RouterLink
          v-else-if="route.name !== 'log-in'"
          class="button button-secondary"
          :to="{ name: 'log-in' }"
        >
          Sign In
        </RouterLink>
      </div>
    </header>

    <main
      id="main-content"
      ref="main"
      tabindex="-1"
    >
      <SessionUnavailable
        v-if="unavailableProblem"
        :problem="unavailableProblem"
      />
      <template v-else>
        <!-- Announced through the app announcer when it appears; the view below stays mounted. -->
        <div
          v-if="sessionCheckProblem"
          class="notice notice-error session-check"
          data-testid="session-check"
        >
          <p>Grimoire could not confirm your session. This page is unchanged.</p>
          <button
            type="button"
            class="button button-secondary"
            :aria-disabled="rechecking ? 'true' : undefined"
            @click="recheck"
          >
            Check Again
          </button>
        </div>
        <RouterView v-slot="{ Component }">
          <!-- A new key when the signed-in user changes, so no view state outlives that user. -->
          <component
            :is="Component"
            :key="sessionViewGeneration"
          />
        </RouterView>
      </template>
      <!-- App-wide announcements that outlive a view; no role, so views keep their own status. -->
      <div
        class="visually-hidden"
        aria-live="polite"
        aria-atomic="true"
        data-testid="app-announcer"
      >
        {{ announcement }}
      </div>
    </main>

    <!-- Outside the routed view and its key, so a notice outlives a redirect and a remount. -->
    <NoticeStack />

    <footer class="site-footer">
      <p>Grimoire · Collection and deck lab</p>
    </footer>
  </div>
</template>
