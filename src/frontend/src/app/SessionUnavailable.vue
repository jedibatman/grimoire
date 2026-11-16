<script setup lang="ts">
import { computed, ref } from 'vue'

import type { ApiProblem } from '@/api'
import { announce } from '@/shared/announcer'
import { refreshSession } from '@/shared/session'

const props = defineProps<{ problem: ApiProblem }>()

const retrying = ref(false)

const copy = computed(() =>
  props.problem.kind === 'identity-unavailable'
    ? {
        heading: 'Sign-In Is Unavailable',
        body: 'Grimoire cannot check your session right now. Your data is safe. Try again in a moment.',
      }
    : {
        heading: 'Session Check Failed',
        body: 'Grimoire could not confirm whether this browser is signed in. Check your connection and try again.',
      },
)

async function retry(): Promise<void> {
  if (retrying.value) {
    return
  }
  retrying.value = true
  void announce('Checking your session…')
  try {
    // Signed in: the shell restores the view and moves focus to its heading. Signed out: the
    // shell goes to sign-in, as it does for any recheck that resolves this state.
    const outcome = await refreshSession()
    if (!outcome.ok) {
      void announce('Still unavailable. Try again in a moment.')
    }
  } finally {
    retrying.value = false
  }
}
</script>

<template>
  <section
    class="content-panel"
    aria-labelledby="session-unavailable-heading"
  >
    <h1
      id="session-unavailable-heading"
      tabindex="-1"
    >
      {{ copy.heading }}
    </h1>
    <p>{{ copy.body }}</p>
    <div class="form-actions">
      <button
        type="button"
        class="button"
        :aria-disabled="retrying ? 'true' : undefined"
        @click="retry"
      >
        Try Again
      </button>
    </div>
  </section>
</template>
