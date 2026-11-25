<script setup lang="ts">
import type { AnalyticsDashboardMovement } from '@/api'

import { deltaSign, deltaWord, movementDetail } from './presentation'

defineProps<{
  /** Prefixes the section's heading and caption ids: `analytics-movers` or `analytics-losers`. */
  idPrefix: string
  title: string
  lede: string
  caption: string
  rows: readonly AnalyticsDashboardMovement[]
  emptyMessage: string
}>()
</script>

<template>
  <section
    class="analytics-section"
    :aria-labelledby="`${idPrefix}-title`"
    :data-testid="idPrefix"
  >
    <h2 :id="`${idPrefix}-title`">
      {{ title }}
    </h2>
    <p class="section-lede">
      {{ lede }}
    </p>
    <p
      v-if="rows.length === 0"
      class="empty-copy"
    >
      {{ emptyMessage }}
    </p>
    <table
      v-else
      class="analytics-table"
    >
      <caption>{{ caption }}</caption>
      <thead>
        <tr>
          <th scope="col">
            Position
          </th>
          <th scope="col">
            Change
          </th>
          <th scope="col">
            Current value
          </th>
        </tr>
      </thead>
      <tbody>
        <tr
          v-for="row in rows"
          :key="row.positionKey"
        >
          <th scope="row">
            <span class="position-name">{{ row.name }}</span>
            <span class="position-detail">{{ movementDetail(row) }}</span>
          </th>
          <td>
            <span
              class="delta-badge"
              :class="`delta-${deltaSign(row.deltaValueUsd)}`"
            >{{ row.deltaValueUsdDisplay }}<span class="visually-hidden"> ({{ deltaWord(deltaSign(row.deltaValueUsd)) }})</span></span>
          </td>
          <td>{{ row.currentValueUsdDisplay }}</td>
        </tr>
      </tbody>
    </table>
  </section>
</template>
