<script setup lang="ts">
import { RouterLink } from 'vue-router'
</script>

<template>
  <section
    class="content-panel"
    aria-labelledby="workspace-title"
  >
    <p class="eyebrow">
      Target Foundation
    </p>
    <h1
      id="workspace-title"
      tabindex="-1"
    >
      Grimoire Rewrite Workspace
    </h1>
    <p class="lede">
      Vue is running as the browser foundation for the local .NET replacement.
      Product routes will arrive as bounded OpenSpec changes.
    </p>

    <dl class="status-card">
      <div>
        <dt>Frontend</dt>
        <dd>Vue 3 + TypeScript</dd>
      </div>
      <div>
        <dt>Runtime</dt>
        <dd>Local Target</dd>
      </div>
    </dl>

    <p
      class="status-note"
      role="status"
    >
      This workspace shell is intentionally separate from the frozen Phoenix application.
    </p>

    <RouterLink
      class="text-link"
      to="/catalog"
    >
      Open The Catalog Bootstrap Probe
    </RouterLink>
  </section>
</template>
