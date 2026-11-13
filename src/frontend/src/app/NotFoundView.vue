<script setup lang="ts">
import { RouterLink } from 'vue-router'
</script>

<template>
  <section
    class="content-panel"
    aria-labelledby="not-found-title"
  >
    <p class="eyebrow">
      Navigation
    </p>
    <h1
      id="not-found-title"
      tabindex="-1"
    >
      Page Not Found
    </h1>
    <p>The requested workspace route does not exist.</p>
    <RouterLink
      class="text-link"
      :to="{ name: 'workspace' }"
    >
      Return To Workspace
    </RouterLink>
  </section>
</template>
