<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, inject, ref, useTemplateRef, watch, watchEffect, type Ref } from 'vue'
import { RouterLink, useRoute, type RouteLocationRaw } from 'vue-router'

import { printFlavorName, type ApiOutcome, type ApiProblem, type CatalogPrint } from '@/api'
import ManaSymbols from '@/shared/cards/ManaSymbols.vue'
import { safeHttpsUrl } from '@/shared/cards/presentation'
import SetBadge from '@/shared/cards/SetBadge.vue'
import { catalogPrintActionSlotKey, catalogPrintExtrasSlotKey, catalogUrlContextKey } from '@/shared/catalogExtensions'
import { useFocusRecovery } from '@/shared/focusRecovery'

import CatalogImageDialog from './CatalogImageDialog.vue'
import CatalogPrintRow from './CatalogPrintRow.vue'
import CatalogProblem from './CatalogProblem.vue'
import OracleText from './OracleText.vue'
import { enlargedImage, faceAt, featuredImage, oracleReleaseBadge, printReleaseBadge, priceRows } from './presentation'
import { allPrints, hasReleasedGameplayPrint, legalityState, oracleDisplayPrint, setPrintCounts, variationRootId } from './prints'
import { catalogCardQuery, catalogPrintQuery, catalogPrintsQuery } from './queries'
import { rulesSupportCardQuery } from './rules-support/queries'
import RulesSupportBadge from './rules-support/RulesSupportBadge.vue'
import RulesSupportRegion from './rules-support/RulesSupportRegion.vue'
import { parseCatalogQuery, toCatalogQuery } from './urlState'

const route = useRoute()

/** The Oracle detail route shows a card's chosen print; the print route shows the requested one. */
const mode = computed(() => (route.meta['catalogDetail'] === 'print' ? 'print' : 'oracle'))
const subject = computed(() => (mode.value === 'print' ? 'print' : 'card'))
const paramId = computed(() => String(route.params['id'] ?? ''))
// Extra URL state the app layer may provide; the back link and print rows carry it along.
const urlContext = inject(catalogUrlContextKey, null) ?? undefined
const searchState = computed(() => parseCatalogQuery(route.query, urlContext))
const context = computed(() => toCatalogQuery(searchState.value, urlContext))
// The print action another feature embeds; nothing renders when none is provided.
const printActionSlot = inject(catalogPrintActionSlotKey, null)
// What other features add beside each print row, outside its link, and on the featured print, in
// order; nothing when none do.
const printExtras = inject(catalogPrintExtrasSlotKey, [])

// Print route: the print first, then its Oracle card. Oracle route: the card and its prints, then
// the chosen print's own record, which carries its printed name.
const requestedPrintQuery = useQuery(() => ({
  ...catalogPrintQuery(paramId.value),
  enabled: mode.value === 'print',
}))
const cardId = computed<string | null>(() => {
  if (mode.value === 'oracle') {
    return paramId.value
  }
  const outcome = requestedPrintQuery.data.value
  return outcome?.ok ? outcome.data.oracle_card_id : null
})
const cardQuery = useQuery(() => ({ ...catalogCardQuery(cardId.value ?? ''), enabled: cardId.value !== null }))
const printsQuery = useQuery(() => ({ ...catalogPrintsQuery(cardId.value ?? ''), enabled: cardId.value !== null }))
// Rules support loads beside the card, not after it: the Oracle route knows the id from the address
// and the print route from its print. The badge and region read this same cache entry.
useQuery(() => ({ ...rulesSupportCardQuery(cardId.value ?? ''), enabled: cardId.value !== null }))

const card = computed(() => (cardQuery.data.value?.ok ? cardQuery.data.value.data : null))
const grouped = computed(() => (printsQuery.data.value?.ok ? printsQuery.data.value.data : null))
/** Every print this page shows, for the print-action slot to check a `catalog_print_id` against. */
const pagePrintIds = computed(() => {
  const ids = grouped.value ? allPrints(grouped.value).map((print) => print.id) : []
  const shown = shownPrint.value?.id
  return shown && !ids.includes(shown) ? [...ids, shown] : ids
})

/** The Oracle route's print: the one the search's set and rarity filters matched, else the featured one. */
const oraclePrint = computed<CatalogPrint | null>(() =>
  grouped.value && card.value
    ? oracleDisplayPrint(grouped.value, card.value.featured_print_id, searchState.value)
    : null,
)
const featuredPrintQuery = useQuery(() => ({
  ...catalogPrintQuery(oraclePrint.value?.id ?? ''),
  enabled: mode.value === 'oracle' && oraclePrint.value !== null,
}))
const individualPrint = computed(() => {
  const outcome = (mode.value === 'print' ? requestedPrintQuery : featuredPrintQuery).data.value
  return outcome?.ok ? outcome.data : null
})

/** The print the page presents: the requested print, or the Oracle route's chosen print. */
const shownPrint = computed<CatalogPrint | null>(() => (mode.value === 'print' ? individualPrint.value : oraclePrint.value))

/** What the page needs from each request it depends on. */
interface TrackedQuery {
  data: Readonly<Ref<ApiOutcome<unknown> | undefined>>
  isError: Readonly<Ref<boolean>>
  isFetching: Readonly<Ref<boolean>>
  refetch: () => Promise<unknown>
}
const required = computed<TrackedQuery[]>(() =>
  mode.value === 'print'
    ? [requestedPrintQuery, ...(cardId.value === null ? [] : [cardQuery, printsQuery])]
    : [cardQuery, printsQuery],
)

/** The first failure among the requests the page needs, in request order. */
const failure = computed<{ problem: ApiProblem | null } | null>(() => {
  for (const query of required.value) {
    if (query.isError.value) {
      return { problem: null }
    }
    const outcome = query.data.value
    if (outcome && !outcome.ok) {
      // A malformed identifier is a 400; it reads as a missing card or print.
      const problem = outcome.problem
      return { problem: problem.kind === 'validation' ? { ...problem, kind: 'not-found' } : problem }
    }
  }
  return null
})
const loading = computed(
  () => failure.value === null && (mode.value === 'print' && cardId.value === null ? true : required.value.some((query) => query.data.value === undefined)),
)
const fetching = computed(() => required.value.some((query) => query.isFetching.value))
const ready = computed(() => failure.value === null && !loading.value && card.value !== null && grouped.value !== null)

/** Card name on the Oracle route; the print's own record on the print route. */
const detailRecord = computed(() => (mode.value === 'print' ? individualPrint.value : card.value))
const faceIndex = ref(0)
const faces = computed(() => (detailRecord.value?.card_faces ?? []).map((face, index) => ({ index, name: face.name })))
const face = computed(() => (detailRecord.value ? faceAt(detailRecord.value, faceIndex.value) : null))
const faceName = computed(() => face.value?.name ?? card.value?.name ?? '')

const printedAs = computed(() => {
  const record = individualPrint.value
  if (!record || record.id !== shownPrint.value?.id) {
    return null
  }
  const name = printFlavorName(record)
  return name === null || name === faceName.value ? null : name
})

const keywords = computed(() => card.value?.keywords ?? [])
const prices = computed(() => (shownPrint.value ? priceRows(shownPrint.value.prices_display) : []))
const releasedGameplay = computed(() => (grouped.value ? hasReleasedGameplayPrint(grouped.value) : false))
/** Whether the stored legality can be shown, given the catalog data date and the card's first release. */
const legality = computed(() =>
  grouped.value && card.value ? legalityState(grouped.value, card.value.catalog_data_as_of) : null,
)
const badge = computed(() =>
  mode.value === 'print' && shownPrint.value
    ? printReleaseBadge(shownPrint.value)
    : oracleReleaseBadge(shownPrint.value, releasedGameplay.value),
)

const featuredImageUri = computed(() =>
  card.value ? safeHttpsUrl(featuredImage(shownPrint.value, card.value, faceIndex.value)) : null,
)
const enlargedImageUri = computed(() =>
  card.value ? safeHttpsUrl(enlargedImage(shownPrint.value, card.value, faceIndex.value)) : null,
)
const printLine = computed(() =>
  shownPrint.value
    ? `${shownPrint.value.set_name} • ${shownPrint.value.set_code.toUpperCase()} • #${shownPrint.value.collector_number}`
    : null,
)

const counts = computed(() => (grouped.value ? setPrintCounts(grouped.value) : new Map<string, number>()))
const selectedPrintId = computed(() => shownPrint.value?.id ?? null)
const selectedRootId = computed(() => (shownPrint.value ? variationRootId(shownPrint.value) : null))
function repeats(print: CatalogPrint): boolean {
  return (counts.value.get(print.set_code) ?? 0) > 1
}

const backTo = computed<RouteLocationRaw>(() => ({ name: 'catalog', query: context.value }))

const statusText = computed(() => {
  if (loading.value) {
    return mode.value === 'print' ? 'Loading print…' : 'Loading card…'
  }
  if (failure.value) {
    return fetching.value ? 'Checking the catalog again…' : `The ${subject.value} could not be shown.`
  }
  if (!card.value) {
    return ''
  }
  return mode.value === 'print' && shownPrint.value
    ? `Showing ${card.value.name}, ${shownPrint.value.set_name}.`
    : `Showing ${card.value.name}.`
})

watchEffect(() => {
  if (!card.value) {
    return
  }
  document.title =
    mode.value === 'print' && shownPrint.value
      ? `${card.value.name} — ${shownPrint.value.set_name} · Grimoire`
      : `${card.value.name} · Grimoire`
})

const imageDialog = useTemplateRef<InstanceType<typeof CatalogImageDialog>>('image-dialog')
function openImage(event: MouseEvent): void {
  imageDialog.value?.open(event.currentTarget instanceof HTMLElement ? event.currentTarget : null)
}

// A new card or print starts on its front face with the image closed.
watch(
  () => route.fullPath,
  () => {
    faceIndex.value = 0
    imageDialog.value?.close()
  },
)

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const detailTitle = useTemplateRef<HTMLElement>('detail-title')

// A successful retry replaces the problem panel that held focus; move focus to the heading.
useFocusRecovery(() => [loading.value, failure.value, card.value], pageRoot, detailTitle)

function retry(): void {
  for (const query of required.value) {
    if (query.isError.value || query.data.value?.ok === false) {
      void query.refetch()
    }
  }
}
</script>

<template>
  <article
    ref="page-root"
    class="catalog-page detail-page"
    aria-labelledby="detail-title"
  >
    <header class="catalog-header">
      <RouterLink
        class="text-link back-link"
        :to="backTo"
      >
        Back To Search
      </RouterLink>
      <div class="detail-title-row">
        <h1
          id="detail-title"
          ref="detail-title"
          class="catalog-title"
          tabindex="-1"
        >
          {{ card?.name ?? (mode === 'print' ? 'Print Detail' : 'Card Detail') }}
        </h1>
        <!-- Rules support loads beside the card and never holds it up; no badge until it answers. -->
        <RulesSupportBadge
          v-if="ready && card"
          :card-id="card.id"
        />
      </div>
    </header>

    <p
      class="catalog-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <CatalogProblem
      v-if="failure"
      :problem="failure.problem"
      :retrying="fetching"
      :subject="subject"
      @retry="retry"
    />

    <template v-else-if="ready && card && grouped">
      <div class="detail-layout">
        <section
          class="featured-panel"
          aria-labelledby="featured-title"
        >
          <h2
            id="featured-title"
            class="eyebrow"
          >
            Print
          </h2>
          <button
            v-if="featuredImageUri"
            type="button"
            class="featured-image-button"
            aria-haspopup="dialog"
            :aria-label="`Enlarge image of ${faceName}`"
            @click="openImage"
          >
            <img
              :src="featuredImageUri"
              alt=""
              width="488"
              height="680"
              referrerpolicy="no-referrer"
            >
          </button>
          <p
            v-else
            class="no-image"
          >
            No image available
          </p>
          <div
            v-if="shownPrint"
            class="featured-facts"
          >
            <SetBadge
              :set-code="shownPrint.set_code"
              :icon-svg-uri="shownPrint.icon_svg_uri"
              :rarity="shownPrint.rarity"
              size="lg"
            />
            <div>
              <p class="featured-set">
                {{ shownPrint.set_name }}
              </p>
              <p class="featured-meta">
                {{ shownPrint.set_code.toUpperCase() }} • {{ shownPrint.collector_number }}
              </p>
              <p class="featured-meta">
                {{ shownPrint.released_at_display ?? '—' }}
              </p>
            </div>
          </div>
          <component
            :is="printActionSlot"
            v-if="printActionSlot && shownPrint"
            :print-id="shownPrint.id"
            :page-print-ids="pagePrintIds"
            :opened-sets="searchState.sets"
          />
          <template v-if="shownPrint">
            <component
              :is="extra"
              v-for="(extra, index) in printExtras"
              :key="index"
              :print-id="shownPrint.id"
              :oracle-card-id="card.id"
              :name="card.name"
            />
          </template>
        </section>

        <section
          class="details-panel"
          aria-labelledby="face-title"
        >
          <div class="face-heading">
            <h2 id="face-title">
              {{ faceName }}
            </h2>
            <ManaSymbols
              v-if="face && face.mana_symbols.length > 0"
              :tokens="face.mana_symbols"
              size="lg"
            />
          </div>
          <p
            v-if="printedAs"
            class="printed-as"
          >
            Printed as {{ printedAs }}
          </p>
          <div
            v-if="faces.length > 1"
            class="face-selector"
            role="group"
            aria-label="Card face"
          >
            <button
              v-for="option in faces"
              :key="option.index"
              type="button"
              class="face-button"
              :aria-pressed="option.index === faceIndex ? 'true' : 'false'"
              @click="faceIndex = option.index"
            >
              {{ option.name }}
            </button>
          </div>
          <p class="type-line">
            {{ face?.type_line ?? 'Type line unavailable' }}
          </p>

          <section
            v-if="face && face.oracle_text_lines.length > 0"
            aria-labelledby="oracle-text-title"
          >
            <h3 id="oracle-text-title">
              Oracle Text
            </h3>
            <OracleText :lines="face.oracle_text_lines" />
          </section>

          <section
            v-if="keywords.length > 0"
            aria-labelledby="mechanics-title"
          >
            <h3 id="mechanics-title">
              Mechanics
            </h3>
            <ul class="keyword-list">
              <li
                v-for="keyword in keywords"
                :key="keyword"
              >
                {{ keyword }}
              </li>
            </ul>
          </section>

          <section aria-labelledby="colors-title">
            <h3 id="colors-title">
              Colors
            </h3>
            <ManaSymbols
              v-if="(detailRecord?.color_identity_symbols.length ?? 0) > 0"
              :tokens="detailRecord?.color_identity_symbols ?? []"
            />
            <p v-else>
              Colorless
            </p>
          </section>

          <section
            v-if="prices.length > 0"
            aria-labelledby="prices-title"
          >
            <h3 id="prices-title">
              Market Prices
            </h3>
            <dl class="price-list">
              <div
                v-for="row in prices"
                :key="row.label"
              >
                <dt>{{ row.label }}</dt>
                <dd>{{ row.value }}</dd>
              </div>
            </dl>
          </section>

          <p
            class="release-badge"
            :data-tone="badge.tone"
          >
            {{ badge.label }}
          </p>
          <p
            v-if="mode === 'print' && shownPrint?.is_variation"
            class="variation-note"
          >
            This print is a variant of another local print. Image and Oracle text may differ.
          </p>
        </section>

        <section
          v-if="releasedGameplay"
          class="legality-panel"
          aria-labelledby="legality-title"
        >
          <h2 id="legality-title">
            Legality
          </h2>
          <p
            v-if="legality?.kind === 'refresh-pending'"
            class="legality-pending"
          >
            Legality isn't shown because the catalog data, from {{ card.catalog_data_as_of_display }}, may predate
            this card's release on {{ legality.firstRelease.released_at_display ?? legality.firstRelease.released_at }}.
            A catalog refresh will update it.
          </p>
          <table
            v-else
            class="legality-table"
          >
            <tbody>
              <tr
                v-for="row in card.legalities"
                :key="row.key"
              >
                <th scope="row">
                  {{ row.label }}
                </th>
                <td :data-status="row.status">
                  {{ row.display_status }}
                </td>
              </tr>
            </tbody>
          </table>
          <p
            v-if="legality?.kind !== 'refresh-pending' && card.catalog_data_as_of_display"
            class="legality-as-of"
          >
            Catalog data as of {{ card.catalog_data_as_of_display }}.
          </p>
        </section>
      </div>

      <!-- After the detail grid, whose last column is Legality; a release-pending card has it after Release Pending. -->
      <RulesSupportRegion
        v-if="releasedGameplay"
        :card-id="card.id"
      />

      <section
        class="prints-panel"
        aria-labelledby="prints-title"
      >
        <h2 id="prints-title">
          Prints
        </h2>
        <p v-if="grouped.print_families.length === 0">
          No local prints are currently available in the catalog.
        </p>
        <ul
          v-else
          class="print-families"
        >
          <li
            v-for="family in grouped.print_families"
            :key="family.base_print.id"
          >
            <CatalogPrintRow
              :print="family.base_print"
              :context="context"
              :selected-print-id="selectedPrintId"
              :selected-root-id="selectedRootId"
              :show-collector-number="repeats(family.base_print)"
            />
            <component
              :is="extra"
              v-for="(extra, index) in printExtras"
              :key="index"
              :print-id="family.base_print.id"
              :oracle-card-id="card.id"
              :name="card.name"
            />
            <ul
              v-if="family.variations.length > 0"
              class="print-variations"
              :aria-label="`Variations of ${family.base_print.set_name}`"
            >
              <li
                v-for="variation in family.variations"
                :key="variation.id"
              >
                <CatalogPrintRow
                  :print="variation"
                  :context="context"
                  :selected-print-id="selectedPrintId"
                  :selected-root-id="selectedRootId"
                  :show-collector-number="repeats(variation)"
                  variant
                />
                <component
                  :is="extra"
                  v-for="(extra, index) in printExtras"
                  :key="index"
                  :print-id="variation.id"
                  :oracle-card-id="card.id"
                  :name="card.name"
                />
              </li>
            </ul>
          </li>
        </ul>

        <details
          v-if="grouped.special_prints.length > 0"
          class="special-prints"
        >
          <summary>Art and memorabilia ({{ grouped.special_prints.length }})</summary>
          <ul class="print-families">
            <li
              v-for="print in grouped.special_prints"
              :key="print.id"
            >
              <CatalogPrintRow
                :print="print"
                :context="context"
                :selected-print-id="selectedPrintId"
                :selected-root-id="selectedRootId"
                :show-collector-number="repeats(print)"
              />
              <component
                :is="extra"
                v-for="(extra, index) in printExtras"
                :key="index"
                :print-id="print.id"
                :oracle-card-id="card.id"
                :name="card.name"
              />
            </li>
          </ul>
        </details>
      </section>

      <section
        v-if="!releasedGameplay"
        class="release-pending"
        aria-labelledby="release-pending-title"
      >
        <h2 id="release-pending-title">
          Release Pending
        </h2>
        <p>
          This card does not have a released gameplay print yet. Legality details will appear once
          a released print exists in the local catalog.
        </p>
      </section>

      <RulesSupportRegion
        v-if="!releasedGameplay"
        :card-id="card.id"
      />

      <CatalogImageDialog
        ref="image-dialog"
        :face-name="faceName"
        :print-line="printLine"
        :image-uri="enlargedImageUri"
        :faces="faces"
        :selected-face="faceIndex"
        @select-face="faceIndex = $event"
      />
    </template>
  </article>
</template>

<style scoped>
.back-link {
  margin: 0 0 var(--space-lg);
}

.detail-title-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-md) var(--space-lg);
}

.detail-title-row .catalog-title {
  min-width: 0;
  overflow-wrap: anywhere;
}

.detail-layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-xxl);
  margin-top: var(--space-xxl);
}

.featured-panel,
.details-panel,
.legality-panel,
.prints-panel,
.release-pending {
  min-width: 0;
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.featured-image-button {
  display: block;
  width: 100%;
  max-width: 22rem;
  padding: 0;
  border: 0;
  border-radius: var(--radius-card);
  background: transparent;
  cursor: zoom-in;
}

.featured-image-button img {
  display: block;
  width: 100%;
  height: auto;
  border-radius: var(--radius-card);
}

.no-image {
  display: grid;
  max-width: 22rem;
  margin: 0;
  aspect-ratio: 488 / 680;
  place-items: center;
  border: 1px dashed var(--control-border);
  border-radius: var(--radius-card);
  color: var(--muted);
}

.featured-facts {
  display: flex;
  align-items: center;
  gap: var(--space-md);
  margin-top: var(--space-lg);
}

.featured-facts p {
  margin: 0;
  overflow-wrap: anywhere;
}

.featured-set {
  color: var(--text-strong);
  font-weight: var(--weight-strong);
}

.featured-meta {
  color: var(--muted);
  font-size: var(--type-sm);
}

.face-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm) var(--space-lg);
}

.face-heading h2 {
  overflow-wrap: anywhere;
}

.printed-as {
  margin: var(--space-sm) 0 0;
  color: var(--muted);
  font-style: italic;
}

.type-line {
  margin: var(--space-md) 0 0;
  font-weight: var(--weight-label);
}

.details-panel section {
  margin-top: var(--space-xl);
}

.details-panel h3 {
  margin: 0 0 var(--space-sm);
}

.keyword-list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-xs);
  margin: 0;
  padding: 0;
  list-style: none;
}

.keyword-list li {
  padding: var(--space-xxs) var(--space-sm);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-xs);
}

.price-list {
  display: grid;
  gap: var(--space-xs);
  margin: 0;
}

.price-list div {
  display: flex;
  justify-content: space-between;
  gap: var(--space-lg);
}

.price-list dt {
  color: var(--muted);
}

.price-list dd {
  margin: 0;
  font-weight: var(--weight-strong);
}

.release-badge {
  display: inline-block;
  margin: var(--space-xl) 0 0;
  padding: var(--space-xxs) var(--space-md);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-xs);
  color: var(--text-strong);
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-eyebrow);
  text-transform: uppercase;
}

.release-badge[data-tone="released"] {
  border-color: var(--success);
}

.release-badge[data-tone="mixed"] {
  border-color: var(--info);
}

.release-badge[data-tone="pending"] {
  border-color: var(--warning);
}

.variation-note {
  margin: var(--space-md) 0 0;
  color: var(--muted);
}

.legality-table {
  width: 100%;
  margin-top: var(--space-md);
  border-collapse: collapse;
}

.legality-table th,
.legality-table td {
  padding: var(--space-xs) var(--space-sm);
  border-bottom: 1px solid var(--border);
  text-align: start;
}

.legality-table th {
  font-weight: var(--weight-semibold);
}

.legality-table td {
  font-size: var(--type-xs);
  font-weight: var(--weight-strong);
  letter-spacing: var(--tracking-caps);
  text-align: end;
  text-transform: uppercase;
}

.legality-table td[data-status="legal"] {
  color: var(--success-text);
}

.legality-table td[data-status="banned"] {
  color: var(--danger-text);
}

.legality-table td[data-status="restricted"] {
  color: var(--warning-text);
}

.legality-table td[data-status="not_legal"] {
  color: var(--muted);
}

.prints-panel,
.release-pending {
  margin-top: var(--space-xxl);
}

.print-families {
  display: grid;
  gap: var(--space-sm);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
}

.print-variations {
  display: grid;
  gap: var(--space-xs);
  margin: var(--space-xs) 0 0 var(--space-xl);
  padding: 0 0 0 var(--space-md);
  border-left: 2px solid var(--border);
  list-style: none;
}

.special-prints {
  margin-top: var(--space-xl);
}

.special-prints summary {
  min-height: var(--control-height);
  padding-block: var(--space-sm);
  font-weight: var(--weight-strong);
  cursor: pointer;
}

.release-pending p {
  color: var(--muted);
  line-height: var(--leading-body);
}

.legality-pending {
  margin: var(--space-md) 0 0;
  line-height: var(--leading-body);
}

.legality-as-of {
  margin: var(--space-md) 0 0;
  color: var(--muted);
  font-size: var(--type-sm);
}

@media (width >= 60rem) {
  .detail-layout {
    grid-template-columns: minmax(0, 20rem) minmax(0, 1fr) minmax(0, 18rem);
  }
}

@media (width >= 40rem) and (width < 60rem) {
  .detail-layout {
    grid-template-columns: minmax(0, 18rem) minmax(0, 1fr);
  }

  .legality-panel {
    grid-column: 1 / -1;
  }
}
</style>
