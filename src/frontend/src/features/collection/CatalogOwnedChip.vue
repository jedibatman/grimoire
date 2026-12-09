<script setup lang="ts">
import { computed } from 'vue'

import OwnedCount from './OwnedCount.vue'
import { useOwnedCounts } from './ownedCounts'

/**
 * The result-extras slot: the owner's copies of a catalog result's Oracle card. It shows nothing
 * while the count is unknown, so the catalog never says "Not Owned" for a count it does not know.
 */
const props = defineProps<{
  oracleCardId: string
  name: string
  displayPrintId: string
}>()

const counts = useOwnedCounts(() => props.oracleCardId)
const copies = computed(() => counts.value?.copies ?? null)
</script>

<template>
  <OwnedCount
    v-if="copies !== null"
    :copies="copies"
    :name="name"
  />
</template>
