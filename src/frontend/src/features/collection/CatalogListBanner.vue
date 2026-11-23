<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'

import { normalize } from '@/shared/collectionUrlContext'

/** The re-identification notice at the top of the catalog list (the list-banner slot). */
const route = useRoute()
const reidentifying = computed(() => normalize(route.query).return_to_card_id !== undefined)
</script>

<template>
  <p
    v-if="reidentifying"
    class="notice reidentify-banner"
    data-testid="reidentify-banner"
  >
    Select the matching printing to continue editing that MTG collection entry.
  </p>
</template>

<style scoped>
.reidentify-banner {
  border-left-color: var(--warning);
}
</style>
