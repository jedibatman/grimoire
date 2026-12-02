<script setup lang="ts">
import { RouterLink, useRoute, useRouter, type RouteLocationRaw } from 'vue-router'

/**
 * A link to the same route with another query. RouterLink marks every link to the current route
 * and params as the current page, whatever its query, so this link sets `aria-current` itself.
 */
defineOptions({ inheritAttrs: false })

const props = defineProps<{
  to: RouteLocationRaw
  current?: boolean
}>()

/** Emitted only when the click changes the address, so a listener never waits on a no-op. */
const emit = defineEmits<{ navigated: [] }>()

const route = useRoute()
const router = useRouter()

function activate(event: MouseEvent, navigate: (event?: MouseEvent) => Promise<unknown>): void {
  const changesAddress = router.resolve(props.to).fullPath !== route.fullPath
  void navigate(event)
  // `navigate` prevents the default only when it navigates in the app, so a modifier click that
  // opens a new tab or window does not count. Choosing the address already shown navigates nowhere.
  if (event.defaultPrevented && changesAddress) {
    emit('navigated')
  }
}
</script>

<template>
  <RouterLink
    v-slot="{ href, navigate }"
    :to="to"
    custom
  >
    <a
      v-bind="$attrs"
      :href="href"
      :aria-current="current ? 'page' : undefined"
      @click="activate($event, navigate)"
    ><slot /></a>
  </RouterLink>
</template>
