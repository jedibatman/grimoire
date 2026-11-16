<script setup lang="ts">
import { RouterLink } from 'vue-router'

import { takeLinkToken } from '@/shared/linkTokenHolder'

// External-approval confirmation arrives in a later slice. Drop any held token unused, so it
// cannot linger in memory; the link itself stays valid until it expires.
takeLinkToken('external-approval')
</script>

<template>
  <section
    class="content-panel"
    aria-labelledby="link-not-available-title"
  >
    <p class="eyebrow">
      Account
    </p>
    <h1
      id="link-not-available-title"
      tabindex="-1"
    >
      Link Not Available Yet
    </h1>
    <p class="lede">
      This target build cannot complete this kind of link yet. Nothing was changed.
    </p>
    <RouterLink
      class="text-link"
      :to="{ name: 'workspace' }"
    >
      Return To Workspace
    </RouterLink>
  </section>
</template>
