<script setup lang="ts">
import type { CatalogRulesSupportProvenance } from '@/api'

defineProps<{ provenance: CatalogRulesSupportProvenance }>()
</script>

<template>
  <p class="provenance">
    Parser {{ provenance.parser_version }}<template v-if="provenance.catalog_data_as_of_display">
      · Catalog data as of {{ provenance.catalog_data_as_of_display }}
    </template>
  </p>
</template>

<style scoped>
.provenance {
  margin: var(--space-sm) 0 0;
  color: var(--muted);
  overflow-wrap: anywhere;
}
</style>
