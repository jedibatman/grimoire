<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { authorizationContinuePath } from '@/api'
import { returnUrlQuery } from '@/shared/returnNavigation'

const route = useRoute()
const router = useRouter()

// Keep the return path when the user goes back to change the address. A sign-in started from
// Continue Authorization returns to the resume path, so going back reopens that mode.
const logInQuery = computed(() => {
  const returnUrl = route.query['returnUrl']
  if (returnUrl === authorizationContinuePath) {
    return { continue: 'authorize' }
  }
  return typeof returnUrl === 'string' ? returnUrlQuery(router, returnUrl) : {}
})
</script>

<template>
  <section
    class="content-panel"
    aria-labelledby="check-email-title"
  >
    <p class="eyebrow">
      Access
    </p>
    <h1
      id="check-email-title"
      tabindex="-1"
    >
      Check Your Email
    </h1>
    <p class="lede">
      If that address can receive mail, a Grimoire sign-in link is on its way. The same link works
      for new and existing accounts, and it expires in 15 minutes.
    </p>
    <p class="status-note">
      Open the link in this browser to finish signing in. You can close this page.
    </p>
    <RouterLink
      class="text-link"
      :to="{ name: 'log-in', query: logInQuery }"
    >
      Use A Different Email
    </RouterLink>
  </section>
</template>
