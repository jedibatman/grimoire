<script setup lang="ts">
import { RouterLink, RouterView } from 'vue-router'
</script>

<template>
  <a
    class="skip-link"
    href="#main-content"
  >Skip To Main Content</a>

  <div class="app-shell">
    <header class="site-header">
      <RouterLink
        class="brand"
        :to="{ name: 'workspace' }"
        aria-label="Grimoire Home"
      >
        <span
          class="brand-mark"
          aria-hidden="true"
        >G</span>
        <span>Grimoire</span>
      </RouterLink>

      <nav aria-label="Primary Navigation">
        <RouterLink :to="{ name: 'workspace' }">
          Workspace
        </RouterLink>
        <RouterLink :to="{ name: 'catalog' }">
          Catalog
        </RouterLink>
      </nav>
    </header>

    <main
      id="main-content"
      tabindex="-1"
    >
      <RouterView />
    </main>

    <footer class="site-footer">
      <p>Local Rewrite Workspace</p>
    </footer>
  </div>
</template>
