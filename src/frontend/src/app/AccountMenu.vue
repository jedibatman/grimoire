<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, useId, watch } from 'vue'
import { RouterLink, START_LOCATION, useRoute, useRouter } from 'vue-router'

import { type MenuItem, navSection, sectionMark } from '@/app/features'
import ThemeControl from '@/app/ThemeControl.vue'

/**
 * The account menu: one button that shows and hides a panel of links, the theme control, and
 * Sign Out. It is a disclosure, not an ARIA menu: the panel holds links, a radio group, and a
 * button, which a `menu` may not contain, and the links keep their native behaviour.
 */
const props = defineProps<{
  /** Already filtered to what this user sees. */
  items: readonly MenuItem[]
  email: string | null
  signingOut: boolean
}>()
const emit = defineEmits<{ signOut: [] }>()

const route = useRoute()
const router = useRouter()
const panelId = useId()
const root = ref<HTMLElement | null>(null)
const button = ref<HTMLButtonElement | null>(null)
const open = ref(false)

function contains(target: EventTarget | null): boolean {
  return target instanceof Node && root.value?.contains(target) === true
}

// The closed button is marked while the current page is one of its items, or under one.
const currentInMenu = computed(() =>
  props.items.some(
    (item) => item.kind === 'route' && (item.entry.to.name === route.name || item.entry.to.name === navSection(route)),
  ),
)

// Escape closes the open menu wherever focus is: a press on the button does not focus it in every
// browser, so the open menu may not hold focus.
function onKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape' && open.value) {
    open.value = false
    button.value?.focus({ focusVisible: true })
  }
}

// Focus moved to an element outside the menu. No `relatedTarget` means the window lost focus, or
// a press landed on something that takes no focus: the menu stays, and the outside press below
// closes it when there was one.
function onFocusout(event: FocusEvent): void {
  if (event.relatedTarget instanceof Node && !contains(event.relatedTarget)) {
    open.value = false
  }
}

function onPointerdown(event: PointerEvent): void {
  if (open.value && !contains(event.target)) {
    open.value = false
  }
}

// A page restored from the back-forward cache comes back as it was left, so the panel closes as
// the page is hidden: Back from API Docs then shows a closed menu.
function onPagehide(): void {
  open.value = false
}

// Any route change closes the panel, except the router's first navigation: the shell mounts
// before that settles, and a press on Account during a cold load must not be undone by it. A path
// change moves focus to the new page's heading (router.ts); a followed item that changes only the
// query leaves with the panel, so the button takes focus instead of the page body.
const stopRouteWatch = router.afterEach((to, from, failure) => {
  if (failure || from === START_LOCATION || to.fullPath === from.fullPath || !open.value) {
    return
  }
  const wasInPanel = focusInPanel()
  open.value = false
  void keepFocus(wasInPanel)
})

onMounted(() => {
  document.addEventListener('pointerdown', onPointerdown)
  document.addEventListener('keydown', onKeydown)
  window.addEventListener('pagehide', onPagehide)
})
onBeforeUnmount(() => {
  document.removeEventListener('pointerdown', onPointerdown)
  document.removeEventListener('keydown', onKeydown)
  window.removeEventListener('pagehide', onPagehide)
  stopRouteWatch()
})

/** Focus that was in the panel and is now nowhere, after the element that held it left: the button takes it. */
async function keepFocus(wasInPanel: boolean): Promise<void> {
  if (!wasInPanel) {
    return
  }
  await nextTick()
  if (document.activeElement === null || document.activeElement === document.body) {
    button.value?.focus()
  }
}

function focusInPanel(): boolean {
  return contains(document.activeElement) && document.activeElement !== button.value
}

// An item can leave while the panel is open (an administrator demoted on a session recheck loses
// Admin). If it held focus, the button takes it instead of the page body.
watch(
  () => props.items,
  () => {
    if (open.value) {
      void keepFocus(focusInPanel())
    }
  },
  { flush: 'pre' },
)

// An item followed before the router's first navigation settles starts from the same place that
// navigation does, so the route watch above lets it pass: close the menu here, and the button takes
// focus if the item held it. An item that is
// exactly the current address changes no route either: close it and return focus to the button.
function onItemClick(to: { readonly name: string }): void {
  if (router.currentRoute.value === START_LOCATION) {
    const wasInPanel = focusInPanel()
    open.value = false
    void keepFocus(wasInPanel)
    return
  }
  if (router.resolve(to).fullPath === route.fullPath) {
    open.value = false
    button.value?.focus()
  }
}

function onSignOut(): void {
  if (!props.signingOut) {
    emit('signOut')
  }
}

// A sign-out that succeeds removes the menu before the flag clears. If the menu is still here
// when it clears, sign-out failed: the panel closes and the button takes focus, so the failure
// notice does not sit over Sign Out.
watch(
  () => props.signingOut,
  (now, before) => {
    if (before && !now && open.value) {
      open.value = false
      button.value?.focus()
    }
  },
)
</script>

<template>
  <nav
    ref="root"
    class="account-menu"
    aria-label="Account"
    data-testid="account-menu"
    @focusout="onFocusout"
  >
    <button
      ref="button"
      type="button"
      class="button button-secondary account-button"
      :aria-expanded="open ? 'true' : 'false'"
      :aria-controls="panelId"
      :data-current="currentInMenu ? 'true' : undefined"
      @click="open = !open"
    >
      Account
    </button>
    <!-- Rendered only while open, so a closed menu holds nothing focusable. -->
    <div
      v-if="open"
      :id="panelId"
      class="account-panel"
    >
      <p
        v-if="email"
        class="account-identity"
      >
        Signed in as {{ email }}
      </p>
      <ul class="account-items">
        <li
          v-for="item in items"
          :key="item.kind === 'route' ? item.entry.to.name : item.link.href"
        >
          <RouterLink
            v-if="item.kind === 'route'"
            :to="item.entry.to"
            v-bind="sectionMark(route, item.entry.to.name)"
            @click="onItemClick(item.entry.to)"
          >
            {{ item.entry.label }}
          </RouterLink>
          <!-- A page the server hosts, outside the router: this link leaves the app. -->
          <a
            v-else
            :href="item.link.href"
          >{{ item.link.label }}</a>
        </li>
      </ul>
      <ThemeControl />
      <button
        type="button"
        class="button button-secondary account-sign-out"
        :aria-disabled="signingOut ? 'true' : undefined"
        @click="onSignOut"
      >
        Sign Out
      </button>
    </div>
  </nav>
</template>

<style scoped>
/* At the end of the header's row, also when the header wraps and the menu is alone on a row. */
.account-menu {
  position: relative;
  margin-inline-start: auto;
}

/*
 * The current mark, for a page that is in the menu: stronger text, and a bottom border thicker
 * than the two-pixel line the links carry, on purpose. The button already has a hairline border
 * on every side, so a line of the links' width would hardly read as a mark. Hovered, the button
 * keeps its hover text colour.
 */
.account-button[data-current="true"] {
  border-bottom-width: var(--space-xxs);
}

.account-button[data-current="true"]:not(:hover) {
  color: var(--text-strong);
}

/*
 * Under the button, at the header's end edge. It is never taller than the space under the header
 * and scrolls inside itself, so Sign Out can be brought into view on a short viewport.
 */
.account-panel {
  position: absolute;
  z-index: var(--layer-popover);
  top: calc(100% + var(--space-xs));
  inset-inline-end: 0;
  display: grid;
  width: max-content;
  max-width: calc(100vw - var(--space-lg) * 2);
  max-height: calc(100dvh - var(--header-block-size, var(--header-height)));
  gap: var(--space-sm);
  padding: var(--space-md);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--surface);
  box-shadow: var(--elevation-popover);
  overflow-y: auto;
}

.account-identity {
  margin: 0;
  color: var(--muted);
  font-size: var(--type-sm);
  overflow-wrap: anywhere;
}

.account-items {
  display: grid;
  margin: 0;
  padding: 0;
  list-style: none;
}

.account-items a {
  display: flex;
  min-height: var(--control-height);
  align-items: center;
  text-decoration: none;
}

.account-items a[aria-current] {
  border-bottom: 2px solid var(--accent);
  color: var(--text-strong);
}

.account-sign-out {
  width: 100%;
}
</style>
