<script setup lang="ts">
import { nextTick, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue'
import { RouterLink, type RouteLocationRaw } from 'vue-router'

import {
  dismissNotice,
  linkNoticeLifetimeMs,
  noticeLifetimeMs,
  notices,
  type NoticeAction,
} from '@/shared/notices'

import { bottomBarBlockSize } from './bottomBar'

type ShownNotice = (typeof notices.value)[number]

const stack = useTemplateRef<HTMLElement>('stack')

// The region is rendered only while a notice shows. It outlives the list by the last notice's
// fade, so that notice can leave the way the others do.
const present = ref(false)

/** The four conditions that hold every timer. */
const hovered = ref(false)
const focusInside = ref(false)
const documentHidden = ref(document.visibilityState === 'hidden')
const dialogOpen = ref(false)

/** Where focus was before it entered the stack, to return it when the last notice leaves. */
let focusOrigin: HTMLElement | null = null

function textId(id: number): string {
  return `notice-${String(id)}-text`
}

function linkTo(action: ShownNotice['action']): RouteLocationRaw {
  return (action as Extract<NoticeAction, { kind: 'link' }>).to
}

// Timers. A timed notice's timer starts when it shows. While a hold condition is true no timer
// runs, and when none is true any more each timed notice starts its full lifetime again.
const timers = new Map<number, ReturnType<typeof setTimeout>>()

function lifetime(notice: ShownNotice): number {
  return notice.action?.kind === 'link' ? linkNoticeLifetimeMs : noticeLifetimeMs
}

function stopTimer(id: number): void {
  clearTimeout(timers.get(id))
  timers.delete(id)
}

// A modal dialog makes the stack inert and dims it, so the reader cannot have read a notice under
// one. Nothing announces a dialog opening, so one observer watches for it, only while a timed
// notice shows.
function anyDialogOpen(): boolean {
  return document.querySelector('dialog[open]') !== null
}
const dialogObserver = new MutationObserver(() => {
  dialogOpen.value = anyDialogOpen()
})
let observingDialogs = false

function watchDialogs(wanted: boolean): void {
  if (wanted === observingDialogs) {
    return
  }
  observingDialogs = wanted
  if (wanted) {
    dialogObserver.observe(document.body, { subtree: true, childList: true, attributes: true, attributeFilter: ['open'] })
    dialogOpen.value = anyDialogOpen()
  } else {
    dialogObserver.disconnect()
    dialogOpen.value = false
  }
}

function syncTimers(): void {
  const timed = notices.value.filter((notice) => notice.timed)
  watchDialogs(timed.length > 0)
  const held = hovered.value || focusInside.value || documentHidden.value || dialogOpen.value
  const running = held ? [] : timed
  for (const id of [...timers.keys()]) {
    if (!running.some((notice) => notice.id === id)) {
      stopTimer(id)
    }
  }
  for (const notice of running) {
    if (!timers.has(notice.id)) {
      timers.set(
        notice.id,
        setTimeout(() => {
          timers.delete(notice.id)
          dismissNotice(notice.id)
        }, lifetime(notice)),
      )
    }
  }
}

/** The view's focusable heading, or the main landmark. */
function viewHeading(): HTMLElement | null {
  return document.querySelector<HTMLElement>('main h1[tabindex="-1"]') ?? document.querySelector<HTMLElement>('main')
}

function firstControl(id: number): HTMLElement | null {
  return stack.value?.querySelector<HTMLElement>(`[data-notice-id="${String(id)}"] :is(a, button)`) ?? null
}

// When the notice that holds focus leaves, focus goes to the next notice, else the previous one,
// else back where it came from, else to the view's heading: never to the page body. A neighbouring
// notice takes focus only from a keyboard reader (the leaving control showed the focus ring). After
// a press with a pointer focus goes straight back where it came from, so it does not stay inside
// the stack and hold every timer. Registered before the watcher that removes the region, so focus
// has moved by the time the region goes.
watch(
  notices,
  async (now, before) => {
    const active = document.activeElement
    const holder =
      active instanceof HTMLElement && stack.value?.contains(active) === true
        ? active.closest<HTMLElement>('[data-notice-id]')
        : null
    const held = holder === null ? -1 : before.findIndex((notice) => String(notice.id) === holder.dataset['noticeId'])
    if (held === -1 || now.some((notice) => notice.id === before[held]?.id)) {
      return
    }
    // Notices that were ahead of it and still show sit ahead of its successor. A notice that
    // replaced it under its key is the newest, so it is the successor when nothing else follows.
    const ahead = before.slice(0, held).filter((notice) => now.some((showing) => showing.id === notice.id)).length
    const byKeyboard = active instanceof HTMLElement && active.matches(':focus-visible')
    await nextTick()
    const successor = byKeyboard ? (now[ahead] ?? now[ahead - 1]) : undefined
    const target =
      successor !== undefined ? firstControl(successor.id) : focusOrigin?.isConnected === true ? focusOrigin : viewHeading()
    // After a pointer press the reader is looking at the stack, not at where focus returns, so
    // the page must not scroll there.
    target?.focus({ preventScroll: !byKeyboard })
    // A control removed from the document sends no focusout.
    focusInside.value = stack.value?.contains(document.activeElement) === true
  },
  { flush: 'pre' },
)

// Notices that stay can outgrow the viewport, and the stack then scrolls inside itself. The newest
// notice is at its end, so a notice that arrives brings the end into view.
watch(
  notices,
  (now, before) => {
    const element = stack.value
    if (element !== null && now.some((notice) => !before.some((showing) => showing.id === notice.id))) {
      element.scrollTop = element.scrollHeight
    }
  },
  { flush: 'post' },
)

// A card that leaves from under a still pointer sends no pointerleave, so `hovered` would hold
// the other notices' timers until the pointer next moved. Ask the browser once a notice has gone.
function recheckHover(): void {
  if (hovered.value && stack.value?.matches(':hover') !== true) {
    hovered.value = false
  }
}

watch(
  notices,
  (now, before) => {
    if (before.some((notice) => !now.some((showing) => showing.id === notice.id))) {
      recheckHover()
    }
  },
  { flush: 'post' },
)

/** Dismisses a notice whose link opens in this tab. A modified press opens it elsewhere and the page stays. */
function onLinkClick(event: MouseEvent, id: number): void {
  if (event.button === 0 && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) {
    dismissNotice(id)
  }
}

function closeWhenEmpty(): void {
  // With motion, the card stayed under the pointer until its fade ended.
  recheckHover()
  if (notices.value.length > 0) {
    return
  }
  present.value = false
  hovered.value = false
  focusInside.value = false
  focusOrigin = null
}

watch(
  () => notices.value.length > 0,
  async (showing) => {
    if (showing) {
      present.value = true
      return
    }
    await nextTick()
    // With motion, the last notice is still fading and the transition closes the region.
    if (stack.value?.querySelector('.notice-leave-active') == null) {
      closeWhenEmpty()
    }
  },
  { immediate: true },
)

watch([notices, hovered, focusInside, documentHidden, dialogOpen], syncTimers, { immediate: true })

// A fixed stack covers the bottom of the page. Its measured extent, from its top edge to the
// bottom of the viewport, becomes the page's bottom scroll padding, so a control focused by
// keyboard scrolls clear of it (WCAG 2.4.11), as the shell does for the sticky header.
const scrollPadding = 'scroll-padding-bottom'
let sizeObserver: ResizeObserver | undefined

function releaseScrollPadding(): void {
  sizeObserver?.disconnect()
  sizeObserver = undefined
  document.documentElement.style.removeProperty(scrollPadding)
}

function measureScrollPadding(element: HTMLElement): void {
  const covered = Math.ceil(window.innerHeight - element.getBoundingClientRect().top)
  document.documentElement.style.setProperty(scrollPadding, `${String(Math.max(covered, 0))}px`)
}

watch(
  stack,
  (element) => {
    releaseScrollPadding()
    if (element === null || typeof ResizeObserver === 'undefined') {
      return
    }
    sizeObserver = new ResizeObserver(() => {
      measureScrollPadding(element)
    })
    sizeObserver.observe(element)
  },
  { flush: 'post' },
)

// The stack sits on the phone's bottom bar. A change of the bar's height moves the stack without
// resizing it, so the observer above does not fire: measure again.
watch(
  bottomBarBlockSize,
  () => {
    if (stack.value !== null) {
      measureScrollPadding(stack.value)
    }
  },
  { flush: 'post' },
)

function onVisibilityChange(): void {
  documentHidden.value = document.visibilityState === 'hidden'
}
onMounted(() => {
  document.addEventListener('visibilitychange', onVisibilityChange)
})
onBeforeUnmount(() => {
  document.removeEventListener('visibilitychange', onVisibilityChange)
  watchDialogs(false)
  releaseScrollPadding()
  for (const id of [...timers.keys()]) {
    stopTimer(id)
  }
})

function inStack(node: EventTarget | null): boolean {
  return node instanceof Node && stack.value?.contains(node) === true
}

function onFocusIn(event: FocusEvent): void {
  focusInside.value = true
  if (event.relatedTarget instanceof HTMLElement && !inStack(event.relatedTarget)) {
    focusOrigin = event.relatedTarget
  }
}

function onFocusOut(event: FocusEvent): void {
  focusInside.value = inStack(event.relatedTarget)
  // Focus moved on, to another element or to the page body: the place it came from is no longer
  // the place to return. When the window itself loses focus the control stays the active
  // element and takes focus again on return, so the place it came from is kept.
  if (!focusInside.value && !inStack(document.activeElement)) {
    focusOrigin = null
  }
}

function onEscape(event: KeyboardEvent): void {
  const holder = event.target instanceof Element ? event.target.closest<HTMLElement>('[data-notice-id]') : null
  if (holder !== null) {
    dismissNotice(Number(holder.dataset['noticeId']))
  }
}

// Undo keeps its label and its focus while it works; the owner of the action replaces or
// withdraws the notice when the answer arrives.
const undoing = ref(new Set<number>())

async function onUndo(notice: ShownNotice): Promise<void> {
  if (notice.action?.kind !== 'undo' || undoing.value.has(notice.id)) {
    return
  }
  undoing.value.add(notice.id)
  try {
    await notice.action.run()
  } finally {
    undoing.value.delete(notice.id)
  }
}
</script>

<template>
  <!-- No live-region role here or below: notify() speaks each notice through the app announcer. -->
  <section
    v-if="present"
    ref="stack"
    class="notice-stack"
    aria-label="Notices"
    data-testid="notice-stack"
    @pointerenter="hovered = true"
    @pointerleave="hovered = false"
    @focusin="onFocusIn"
    @focusout="onFocusOut"
    @keydown.esc="onEscape"
  >
    <TransitionGroup
      name="notice"
      appear
      @after-leave="closeWhenEmpty"
    >
      <div
        v-for="notice in notices"
        :key="notice.id"
        class="notice-card"
        :data-tone="notice.tone"
        :data-notice-id="notice.id"
      >
        <p
          :id="textId(notice.id)"
          class="notice-text"
        >
          {{ notice.text }}
        </p>
        <div class="notice-controls">
          <RouterLink
            v-if="notice.action?.kind === 'link'"
            class="text-link"
            :to="linkTo(notice.action)"
            @click="onLinkClick($event, notice.id)"
          >
            {{ notice.action.label }}
          </RouterLink>
          <button
            v-else-if="notice.action?.kind === 'undo'"
            type="button"
            class="button button-secondary"
            :aria-describedby="textId(notice.id)"
            :aria-disabled="undoing.has(notice.id) ? 'true' : undefined"
            @click="onUndo(notice)"
          >
            Undo
          </button>
          <button
            type="button"
            class="button button-secondary"
            :aria-describedby="textId(notice.id)"
            @click="dismissNotice(notice.id)"
          >
            Dismiss
          </button>
        </div>
      </div>
    </TransitionGroup>
  </section>
</template>

<style scoped>
/*
 * Fixed to the bottom of the viewport, outside the routed view. The container's padding is the
 * gap to the viewport's edges and takes no pointer events, so only the notices cover the page.
 * It is never taller than the viewport and scrolls inside itself.
 */
.notice-stack {
  position: fixed;
  z-index: var(--layer-notice);
  right: 0;
  bottom: env(safe-area-inset-bottom);
  left: 0;
  display: flex;
  max-height: calc(100dvh - env(safe-area-inset-bottom));
  flex-direction: column;
  gap: var(--space-sm);
  padding: var(--space-lg);
  overflow-y: auto;
  pointer-events: none;
}

.notice-card {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm) var(--space-md);
  padding: var(--space-md) var(--space-lg);
  border: 1px solid var(--border);
  border-inline-start: var(--stripe-width) solid var(--success);
  border-radius: var(--radius-sm);
  color: var(--text-strong);
  background: var(--surface);
  box-shadow: var(--elevation-popover);
  line-height: var(--leading-body);
  pointer-events: auto;
}

.notice-card[data-tone="warning"] {
  border-inline-start-color: var(--warning);
}

.notice-card[data-tone="failure"] {
  border-inline-start-color: var(--danger);
}

.notice-text {
  flex: 1 1 12rem;
  margin: 0;
  overflow-wrap: anywhere;
}

.notice-controls {
  display: flex;
  align-items: center;
  gap: var(--space-md);
  margin-inline-start: auto;
}

.notice-controls .text-link {
  margin-top: 0;
}

/*
 * On a phone a signed-in shell fixes its primary links to the bottom of the viewport, and the
 * stack sits on that bar. The bar's measured height already holds the safe-area inset, which is
 * zero unless the page opts into `viewport-fit=cover` (`index.html` does not); its minimum height
 * stands in until the shell has measured it.
 */
@media (width <= 34rem) {
  .app-shell.has-primary-nav .notice-stack {
    bottom: var(--bottom-bar-block-size, var(--bottom-bar-height));
    max-height: calc(100dvh - var(--bottom-bar-block-size, var(--bottom-bar-height)));
  }
}

@media (width >= 48rem) {
  .notice-stack {
    left: auto;
    width: min(100%, calc(24rem + var(--space-lg) * 2));
  }
}

@media (prefers-reduced-motion: no-preference) {
  .notice-enter-active,
  .notice-leave-active {
    transition: opacity var(--duration-fast) var(--ease-standard);
  }

  .notice-enter-from,
  .notice-leave-to {
    opacity: 0;
  }
}
</style>
