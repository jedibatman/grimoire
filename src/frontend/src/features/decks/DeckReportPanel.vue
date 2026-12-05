<script setup lang="ts">
import { computed } from 'vue'

import type { DeckReport } from '@/api'

import { money, plural } from './presentation'

const props = defineProps<{ report: DeckReport | null }>()

/** The collection's owned-copy counts were unavailable, so owned and missing are unknown, not zero. */
const ownershipUnknown = computed(() => props.report !== null && props.report.totalOwnedQuantity === null)

/**
 * The priced total of every required copy, from the per-card USD anchors. It needs no
 * ownership, so it still shows when the collection could not be read. Sums in cents: a
 * stored price with sub-cent digits is rounded per copy, so the total can differ from the
 * server's exact owned and missing sums by a cent or so.
 */
const deckValue = computed(() => {
  const entries = props.report?.entries ?? []
  let cents = 0
  let unpriced = 0
  for (const entry of entries) {
    const unit = entry.unitPriceUsd === null ? Number.NaN : Number(entry.unitPriceUsd)
    if (Number.isFinite(unit)) {
      cents += Math.round(unit * 100) * entry.requiredQuantity
    } else {
      unpriced += entry.requiredQuantity
    }
  }
  return valueText((cents / 100).toFixed(2), unpriced)
})

function valueText(value: string | null, unpriced: number | null): string {
  if (value === null) {
    return 'Unknown'
  }
  const amount = money(value) ?? 'Unknown'
  return unpriced !== null && unpriced > 0 ? `${amount} (partial)` : amount
}
</script>

<template>
  <section
    class="deck-report"
    aria-labelledby="deck-report-title"
  >
    <h2 id="deck-report-title">
      Ownership And Value
    </h2>

    <p
      v-if="report === null"
      class="notice"
    >
      The report is unavailable while the card catalog cannot be read.
    </p>

    <template v-else>
      <p
        v-if="ownershipUnknown"
        class="notice"
        data-testid="ownership-unknown"
      >
        <strong>Ownership unknown.</strong>
        Your collection could not be read, so owned and missing copies and their values are
        unknown. The deck value, mana curve, colors, and legality are still shown.
      </p>

      <dl class="report-metrics">
        <div>
          <dt>Required copies</dt>
          <dd>{{ report.totalRequiredQuantity }}</dd>
        </div>
        <div>
          <dt>Owned copies</dt>
          <dd>{{ report.totalOwnedQuantity === null ? 'Unknown' : `${report.totalOwnedQuantity} of ${report.totalRequiredQuantity}` }}</dd>
        </div>
        <div>
          <dt>Missing copies</dt>
          <dd>{{ report.totalMissingQuantity === null ? 'Unknown' : report.totalMissingQuantity }}</dd>
        </div>
        <div>
          <dt>Deck value</dt>
          <dd data-testid="deck-value">
            {{ deckValue }}
          </dd>
        </div>
        <div>
          <dt>Owned value</dt>
          <dd>{{ valueText(report.currentValueUsd, report.ownedQuantityWithoutPrice) }}</dd>
        </div>
        <div>
          <dt>Missing value</dt>
          <dd>{{ valueText(report.missingValueUsd, report.missingQuantityWithoutPrice) }}</dd>
        </div>
      </dl>
      <p
        v-if="report.priceAnchorUnavailableEntryCount > 0"
        class="field-hint"
      >
        {{ plural(report.priceAnchorUnavailableEntryCount, 'card has', 'cards have') }} no USD price, so values leave them out.
      </p>

      <div class="report-tables">
        <table class="report-table">
          <caption>Mana curve</caption>
          <thead>
            <tr>
              <th scope="col">
                Mana value
              </th>
              <th scope="col">
                Copies
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="bucket in report.curveBuckets"
              :key="bucket.label"
            >
              <th scope="row">
                {{ bucket.label }}
              </th>
              <td>{{ bucket.quantity }}</td>
            </tr>
            <tr v-if="report.curveUnavailableQuantity > 0">
              <th scope="row">
                Unavailable
              </th>
              <td>{{ report.curveUnavailableQuantity }}</td>
            </tr>
          </tbody>
        </table>

        <table class="report-table">
          <caption>Colors</caption>
          <thead>
            <tr>
              <th scope="col">
                Color
              </th>
              <th scope="col">
                Copies
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="color in report.colorTotals"
              :key="color.symbol"
            >
              <th scope="row">
                {{ color.label }}
              </th>
              <td>{{ color.quantity }}</td>
            </tr>
            <tr v-if="report.colorUnavailableQuantity > 0">
              <th scope="row">
                Unavailable
              </th>
              <td>{{ report.colorUnavailableQuantity }}</td>
            </tr>
          </tbody>
        </table>

        <table class="report-table">
          <caption>{{ report.legality.label }} legality</caption>
          <thead>
            <tr>
              <th scope="col">
                Status
              </th>
              <th scope="col">
                Copies
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="row in report.legality.statuses"
              :key="row.status"
            >
              <th scope="row">
                {{ row.label }}
              </th>
              <td>{{ row.quantity }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </template>
  </section>
</template>

<style scoped>
.deck-report {
  margin-top: var(--space-section);
}

.report-metrics {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 10rem), 1fr));
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
}

.report-metrics div {
  padding: var(--space-md) var(--space-lg);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--surface);
}

.report-metrics dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.report-metrics dd {
  margin: var(--space-xxs) 0 0;
  color: var(--text-strong);
  font-size: var(--type-lg);
  font-weight: var(--weight-strong);
  overflow-wrap: anywhere;
}

.report-tables {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 14rem), 1fr));
  gap: var(--space-lg);
  margin-top: var(--space-lg);
}

.report-table {
  width: 100%;
  border-collapse: collapse;
}

.report-table caption {
  margin-bottom: var(--space-xs);
  font-weight: var(--weight-label);
  text-align: start;
}

.report-table th,
.report-table td {
  padding: var(--space-xs) var(--space-sm);
  border-bottom: 1px solid var(--border);
  text-align: start;
}

.report-table tbody th {
  font-weight: var(--weight-display);
}

.report-table td {
  font-variant-numeric: tabular-nums;
  text-align: end;
}
</style>
