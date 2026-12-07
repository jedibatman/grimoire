<script setup lang="ts">
import { computed } from 'vue'

import { currentSession } from '@/shared/session'

import SignedInHome from './SignedInHome.vue'
import SignedOutHome from './SignedOutHome.vue'

// The start page for a signed-in owner; the introduction page for everyone else, which includes
// the time before the first session check resolves and a session problem.
const signedIn = computed(() => {
  const session = currentSession.value
  return session?.ok === true && session.data.authenticated
})
</script>

<template>
  <SignedInHome v-if="signedIn" />
  <SignedOutHome v-else />
</template>
