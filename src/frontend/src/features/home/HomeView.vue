<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

import emblem from '@/assets/brand/grimoire-emblem-320.png'
import { currentSession } from '@/shared/session'

// Unknown until the first session check resolves; neither primary action shows before then.
const signedIn = computed(() => {
  const session = currentSession.value
  return session?.ok === true ? session.data.authenticated : null
})
</script>

<template>
  <section
    class="content-panel home-panel"
    aria-labelledby="home-title"
  >
    <img
      class="home-emblem"
      :src="emblem"
      alt=""
      width="160"
      height="160"
    >
    <p class="eyebrow">
      Grimoire
    </p>
    <h1
      id="home-title"
      tabindex="-1"
    >
      Build from the cards you own.
    </h1>
    <p class="lede">
      A personal Magic collection manager with a local MTG catalog and first-party OIDC for the
      API.
    </p>
    <div class="home-actions">
      <RouterLink
        v-if="signedIn === true"
        class="button"
        :to="{ name: 'catalog' }"
      >
        Open The Catalog
      </RouterLink>
      <RouterLink
        v-if="signedIn === true"
        class="button button-secondary"
        :to="{ name: 'collection' }"
      >
        Open Your Collection
      </RouterLink>
      <RouterLink
        v-else-if="signedIn === false"
        class="button"
        :to="{ name: 'log-in' }"
      >
        Access Your Account
      </RouterLink>
      <!-- The server hosts the documentation page, not the app, so this is a full-page link. -->
      <a
        class="button button-secondary"
        href="/api/docs"
      >Explore The API Docs</a>
    </div>
  </section>
</template>

<style scoped>
.home-emblem {
  display: block;
  width: clamp(8rem, 20vw, 10rem);
  height: auto;
  margin-bottom: var(--space-xxl);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
}

.home-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
  margin-top: var(--space-section);
}
</style>
