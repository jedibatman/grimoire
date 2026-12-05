<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

import { currentSession } from '@/shared/session'

/**
 * The premium analytics entry on the collection index. It reads only the session flag, which
 * routes the user; the server authorizes every analytics call.
 */
const entitled = computed(() => {
  const session = currentSession.value
  return session?.ok === true && session.data.authenticated && session.data.hasAnalyticsCapability
})
</script>

<template>
  <section
    class="analytics-panel"
    aria-labelledby="analytics-panel-title"
  >
    <div class="analytics-panel-copy">
      <h2
        id="analytics-panel-title"
        class="analytics-panel-title"
      >
        Premium analytics
      </h2>
      <p class="analytics-panel-lead">
        Daily snapshot history, movers, losers, and concentration.
      </p>
      <p
        v-if="entitled"
        class="analytics-panel-message"
      >
        Your account can open the premium analytics dashboard right now.
      </p>
      <p
        v-else
        class="analytics-panel-message"
      >
        Analytics access is granted manually per account. Ask an operator to grant access to unlock
        the paid analytics surface.
      </p>
    </div>
    <RouterLink
      v-if="entitled"
      class="button"
      :to="{ name: 'analytics' }"
    >
      Open analytics
    </RouterLink>
    <p
      v-else
      class="analytics-panel-locked"
    >
      Locked for this account
    </p>
  </section>
</template>

<style scoped>
.analytics-panel {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-lg);
  margin-top: var(--space-xxl);
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.analytics-panel-copy {
  flex: 1 1 20rem;
  min-width: 0;
}

.analytics-panel-title {
  margin: 0;
  color: var(--link);
  font-family: inherit;
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-eyebrow);
  text-transform: uppercase;
}

.analytics-panel-lead {
  margin: var(--space-sm) 0 0;
  color: var(--text-strong);
  font-size: var(--type-md);
  font-weight: var(--weight-strong);
}

.analytics-panel-message {
  margin: var(--space-sm) 0 0;
  color: var(--muted);
  line-height: var(--leading-snug);
}

.analytics-panel-locked {
  margin: 0;
  padding: var(--space-xs) var(--space-lg);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-pill);
  color: var(--muted);
  font-weight: var(--weight-strong);
}
</style>
