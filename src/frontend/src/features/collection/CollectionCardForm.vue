<script setup lang="ts">
import { computed, nextTick, useTemplateRef } from 'vue'
import { RouterLink, type RouteLocationRaw } from 'vue-router'

import type { CollectionFinish } from '@/api'
import SetBadge from '@/shared/cards/SetBadge.vue'

import { finishChoices, summaryErrors, type CardFormValues, type FormMode, type PrintSummary } from './formState'
import { conditions, copyCount, finishLabel, manualGames } from './presentation'

export type SaveMode = 'save' | 'save_and_add_another'

const props = withDefaults(
  defineProps<{
    /** Keeps ids unique when the form shows inside a dialog on another page. */
    idPrefix: string
    mode: FormMode
    /** The locked print, or `null` for a manual entry. */
    print: PrintSummary | null
    /** The existing group's finish is `unknown`, so "Unknown" stays selectable. */
    keepUnknown?: boolean
    /** How many copies the edited entry holds; above one, the form says that it changes them all. */
    copies?: number
    errors?: Readonly<Record<string, readonly string[]>>
    /** A form-level message with no field, such as the conflict retry message. */
    summaryMessage?: string | null
    saving?: boolean
    saveAndAddAnother?: boolean
    changePrintTo?: RouteLocationRaw | null
    /** A link back; without one, Cancel emits `cancel` (the add-print dialog). */
    cancelTo?: RouteLocationRaw | null
    /** Section headings: 2 on a page, 3 inside the add-print dialog. */
    headingLevel?: 2 | 3
  }>(),
  {
    keepUnknown: false,
    copies: 0,
    errors: () => ({}),
    summaryMessage: null,
    saving: false,
    saveAndAddAnother: false,
    changePrintTo: null,
    cancelTo: null,
    headingLevel: 2,
  },
)

const values = defineModel<CardFormValues>('values', { required: true })
const emit = defineEmits<{ submit: [mode: SaveMode]; cancel: [] }>()

function set(key: keyof CardFormValues, value: string): void {
  values.value = { ...values.value, [key]: value }
}

function inputValue(event: Event): string {
  const target = event.target
  return target instanceof HTMLInputElement || target instanceof HTMLSelectElement || target instanceof HTMLTextAreaElement
    ? target.value
    : ''
}

const manual = computed(() => props.print === null)
const choices = computed(() => finishChoices(props.print))
/** The add-print dialog shows finish as a chip or radio group; the full form uses a select. */
const finishAsChoice = computed(() => props.mode === 'catalog-create')

const finishOptions = computed(() => {
  const options: { value: string; label: string }[] = []
  if (props.keepUnknown) {
    options.push({ value: 'unknown', label: 'Unknown' })
  } else if (props.mode !== 'edit') {
    options.push({ value: 'unknown', label: 'Select a finish' })
  }
  options.push(...choices.value.map((finish) => ({ value: finish, label: finishLabel(finish) })))
  const current = values.value.finish
  if (current !== '' && !options.some((option) => option.value === current)) {
    // A finish the print no longer advertises still shows as selected.
    options.push({ value: current, label: current === 'unknown' ? 'Unknown' : finishLabel(current as CollectionFinish) })
  }
  return options
})

/** The fields this form shows, by error key. */
const visibleFields = computed(() => {
  const fields = ['quantity', 'finish', 'condition', 'notes']
  return manual.value ? ['game', 'name', 'set_code', 'collector_number', ...fields] : fields
})

const errorList = computed(() => summaryErrors(props.errors))
const hiddenErrors = computed(() => errorList.value.some((error) => !visibleFields.value.includes(error.field)))
const showSummary = computed(() => errorList.value.length > 0 || props.summaryMessage !== null)

const id = (field: string) => `${props.idPrefix}-${field}`
const errorId = (field: string) => `${props.idPrefix}-${field}-error`
const summaryId = computed(() => `${props.idPrefix}-summary`)

function fieldErrors(field: string): string | null {
  const messages = props.errors[field] ?? []
  return messages.length > 0 ? messages.join('; ') : null
}

function invalid(field: string): 'true' | undefined {
  return fieldErrors(field) ? 'true' : undefined
}

function describedBy(field: string, hint?: string): string | undefined {
  const ids = [hint, fieldErrors(field) ? errorId(field) : undefined].filter((part): part is string => part !== undefined)
  return ids.length > 0 ? ids.join(' ') : undefined
}

const summary = useTemplateRef<HTMLElement>('summary')

/** Moves focus to the error summary after a failed save. */
async function focusSummary(): Promise<void> {
  await nextTick()
  summary.value?.focus({ focusVisible: true })
}

function focusField(field: string): void {
  const element = document.getElementById(id(field))
  const target =
    element instanceof HTMLFieldSetElement
      ? (element.querySelector<HTMLInputElement>('input:checked') ?? element.querySelector<HTMLInputElement>('input'))
      : element
  target?.focus({ focusVisible: true })
}

function submit(mode: SaveMode): void {
  if (!props.saving) {
    emit('submit', mode)
  }
}

defineExpose({ focusSummary })

const headingTag = computed(() => `h${String(props.headingLevel)}`)
</script>

<template>
  <form
    :id="id('form')"
    class="card-form"
    novalidate
    :aria-describedby="hiddenErrors && manual ? summaryId : undefined"
    @submit.prevent="submit('save')"
  >
    <div
      v-if="showSummary"
      :id="summaryId"
      ref="summary"
      class="error-summary"
      role="group"
      tabindex="-1"
      :aria-labelledby="id('summary-title')"
    >
      <component
        :is="headingTag"
        :id="id('summary-title')"
      >
        Card Not Saved
      </component>
      <p v-if="summaryMessage">
        {{ summaryMessage }}
      </p>
      <ul v-if="errorList.length > 0">
        <li
          v-for="error in errorList"
          :key="`${error.field}:${error.message}`"
        >
          <a
            v-if="visibleFields.includes(error.field)"
            :href="`#${id(error.field)}`"
            @click.prevent="focusField(error.field)"
          >{{ error.label }}: {{ error.message }}</a>
          <span v-else>{{ error.label }}: {{ error.message }}</span>
        </li>
      </ul>
    </div>

    <p
      v-if="copies > 1"
      :id="id('copies-hint')"
      class="field-hint copies-hint"
    >
      Changes here apply to all {{ copyCount(copies) }}.
    </p>

    <section
      v-if="print"
      class="print-summary"
      :aria-labelledby="id('print-title')"
      :aria-describedby="hiddenErrors ? summaryId : undefined"
    >
      <div class="print-summary-heading">
        <SetBadge
          :set-code="print.setCode"
          :icon-svg-uri="print.iconSvgUri"
          :rarity="print.rarity"
        />
        <div>
          <component
            :is="headingTag"
            :id="id('print-title')"
          >
            Catalog print
          </component>
          <p class="field-hint">
            {{ print.setName }} • {{ print.setCode }} #{{ print.collectorNumber }}
          </p>
        </div>
      </div>
      <dl class="print-facts">
        <div>
          <dt>Card</dt>
          <dd>{{ print.name }}</dd>
        </div>
        <div>
          <dt>Set</dt>
          <dd>{{ print.setName }}</dd>
        </div>
        <div>
          <dt>Print</dt>
          <dd>{{ print.setCode }} • #{{ print.collectorNumber }}</dd>
        </div>
      </dl>
      <RouterLink
        v-if="changePrintTo"
        class="button button-secondary"
        :to="changePrintTo"
      >
        Change printing
      </RouterLink>
    </section>
    <p
      v-else
      :id="id('manual-note')"
      class="notice"
    >
      Magic cards are added from the catalog. Use this form for other games.
    </p>

    <template v-if="manual">
      <div class="field">
        <label :for="id('game')">Game</label>
        <select
          :id="id('game')"
          name="game"
          :value="values.game"
          :aria-invalid="invalid('game')"
          :aria-describedby="describedBy('game')"
          @change="set('game', inputValue($event))"
        >
          <option
            v-for="game in manualGames"
            :key="game.value"
            :value="game.value"
          >
            {{ game.label }}
          </option>
        </select>
        <p
          v-if="fieldErrors('game')"
          :id="errorId('game')"
          class="field-error"
        >
          {{ fieldErrors('game') }}
        </p>
      </div>

      <div class="field">
        <label :for="id('name')">Card name</label>
        <input
          :id="id('name')"
          name="name"
          type="text"
          autocomplete="off"
          :value="values.name"
          :aria-invalid="invalid('name')"
          :aria-describedby="describedBy('name')"
          @input="set('name', inputValue($event))"
        >
        <p
          v-if="fieldErrors('name')"
          :id="errorId('name')"
          class="field-error"
        >
          {{ fieldErrors('name') }}
        </p>
      </div>

      <div class="field-row">
        <div class="field">
          <label :for="id('set_code')">Set code</label>
          <input
            :id="id('set_code')"
            name="set_code"
            type="text"
            autocomplete="off"
            placeholder="SVP"
            :value="values.setCode"
            :aria-invalid="invalid('set_code')"
            :aria-describedby="describedBy('set_code')"
            @input="set('setCode', inputValue($event))"
          >
          <p
            v-if="fieldErrors('set_code')"
            :id="errorId('set_code')"
            class="field-error"
          >
            {{ fieldErrors('set_code') }}
          </p>
        </div>

        <div class="field">
          <label :for="id('collector_number')">Collector number</label>
          <input
            :id="id('collector_number')"
            name="collector_number"
            type="text"
            autocomplete="off"
            :value="values.collectorNumber"
            :aria-invalid="invalid('collector_number')"
            :aria-describedby="describedBy('collector_number')"
            @input="set('collectorNumber', inputValue($event))"
          >
          <p
            v-if="fieldErrors('collector_number')"
            :id="errorId('collector_number')"
            class="field-error"
          >
            {{ fieldErrors('collector_number') }}
          </p>
        </div>
      </div>
    </template>

    <div class="field-row">
      <div class="field">
        <label :for="id('quantity')">Quantity</label>
        <input
          :id="id('quantity')"
          name="quantity"
          type="number"
          min="1"
          step="1"
          inputmode="numeric"
          :value="values.quantity"
          :aria-invalid="invalid('quantity')"
          :aria-describedby="describedBy('quantity', copies > 1 ? id('copies-hint') : undefined)"
          @input="set('quantity', inputValue($event))"
        >
        <p
          v-if="fieldErrors('quantity')"
          :id="errorId('quantity')"
          class="field-error"
        >
          {{ fieldErrors('quantity') }}
        </p>
      </div>

      <div
        v-if="finishAsChoice && choices.length === 1"
        class="field"
      >
        <span class="field-label">Finish</span>
        <p
          :id="id('finish')"
          class="finish-chip"
          tabindex="-1"
          :aria-describedby="describedBy('finish')"
        >
          {{ finishLabel(choices[0] ?? 'nonfoil') }}
        </p>
        <p
          v-if="fieldErrors('finish')"
          :id="errorId('finish')"
          class="field-error"
        >
          {{ fieldErrors('finish') }}
        </p>
      </div>

      <fieldset
        v-else-if="finishAsChoice"
        :id="id('finish')"
        class="field finish-choices"
      >
        <legend class="field-label">
          Finish
        </legend>
        <div class="segmented">
          <label
            v-for="finish in choices"
            :key="finish"
          >
            <input
              type="radio"
              :name="id('finish-choice')"
              :value="finish"
              :checked="values.finish === finish"
              :aria-invalid="invalid('finish')"
              :aria-describedby="describedBy('finish')"
              @change="set('finish', finish)"
            >
            <span>{{ finishLabel(finish) }}</span>
          </label>
        </div>
        <p
          v-if="fieldErrors('finish')"
          :id="errorId('finish')"
          class="field-error"
        >
          {{ fieldErrors('finish') }}
        </p>
      </fieldset>

      <div
        v-else
        class="field"
      >
        <label :for="id('finish')">Finish</label>
        <select
          :id="id('finish')"
          name="finish"
          :value="values.finish"
          :aria-invalid="invalid('finish')"
          :aria-describedby="describedBy('finish')"
          @change="set('finish', inputValue($event))"
        >
          <option
            v-for="option in finishOptions"
            :key="option.value"
            :value="option.value"
          >
            {{ option.label }}
          </option>
        </select>
        <p
          v-if="fieldErrors('finish')"
          :id="errorId('finish')"
          class="field-error"
        >
          {{ fieldErrors('finish') }}
        </p>
      </div>

      <div class="field">
        <label :for="id('condition')">Condition</label>
        <select
          :id="id('condition')"
          name="condition"
          :value="values.condition"
          :aria-invalid="invalid('condition')"
          :aria-describedby="describedBy('condition')"
          @change="set('condition', inputValue($event))"
        >
          <option
            v-for="condition in conditions"
            :key="condition.value"
            :value="condition.value"
          >
            {{ condition.label }}
          </option>
        </select>
        <p
          v-if="fieldErrors('condition')"
          :id="errorId('condition')"
          class="field-error"
        >
          {{ fieldErrors('condition') }}
        </p>
      </div>
    </div>

    <div class="field">
      <label :for="id('notes')">Notes</label>
      <textarea
        :id="id('notes')"
        name="notes"
        rows="3"
        placeholder="Foil, signed, altered art, binder location, acquisition notes..."
        :value="values.notes"
        :aria-invalid="invalid('notes')"
        :aria-describedby="describedBy('notes')"
        @input="set('notes', inputValue($event))"
      />
      <p
        v-if="fieldErrors('notes')"
        :id="errorId('notes')"
        class="field-error"
      >
        {{ fieldErrors('notes') }}
      </p>
    </div>

    <div class="form-actions">
      <button
        type="submit"
        class="button"
        :aria-disabled="saving ? 'true' : undefined"
      >
        {{ saving ? 'Saving…' : 'Save Card' }}
      </button>
      <button
        v-if="saveAndAddAnother"
        type="button"
        class="button button-secondary"
        :aria-disabled="saving ? 'true' : undefined"
        @click="submit('save_and_add_another')"
      >
        Save and add another
      </button>
      <RouterLink
        v-if="cancelTo"
        class="button button-secondary cancel-link"
        :to="cancelTo"
      >
        Cancel
      </RouterLink>
      <button
        v-else
        type="button"
        class="button button-secondary"
        @click="emit('cancel')"
      >
        Cancel
      </button>
    </div>
  </form>
</template>

<style scoped>
.card-form {
  max-width: var(--width-form);
}

.error-summary {
  margin: var(--space-xxl) 0 0;
  padding: var(--space-lg) var(--space-xl);
  border: 1px solid var(--danger);
  border-left-width: var(--stripe-width);
  border-radius: var(--radius-sm);
  color: var(--text-strong);
  background: var(--surface);
}

.error-summary:focus-visible {
  outline-offset: var(--focus-offset);
}

.error-summary h2,
.error-summary h3 {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
}

.error-summary ul {
  margin: var(--space-sm) 0 0;
  padding-inline-start: var(--space-xl);
}

.error-summary li {
  margin-top: var(--space-xxs);
  overflow-wrap: anywhere;
}

.error-summary a {
  color: var(--danger-text);
  font-weight: var(--weight-label);
}

.copies-hint {
  margin-top: var(--space-xxl);
}

.print-summary {
  margin-top: var(--space-xxl);
  padding: var(--space-lg) var(--space-xl);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.print-summary-heading {
  display: flex;
  align-items: center;
  gap: var(--space-md);
}

.print-summary h2,
.print-summary h3 {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
}

.print-summary .field-hint {
  overflow-wrap: anywhere;
}

.print-facts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 9rem), 1fr));
  gap: var(--space-md);
  margin: var(--space-lg) 0;
}

.print-facts dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.print-facts dd {
  margin: var(--space-xxs) 0 0;
  color: var(--text-strong);
  font-weight: var(--weight-label);
  overflow-wrap: anywhere;
}

.print-summary .button,
.cancel-link {
  display: inline-flex;
  align-items: center;
  text-decoration: none;
}

.field-row {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 12rem), 1fr));
  gap: 0 var(--space-lg);
}

.field-label {
  font-weight: var(--weight-label);
}

textarea {
  resize: vertical;
}

.finish-choices {
  min-width: 0;
  margin-inline: 0;
  padding: 0;
  border: 0;
}

.finish-choices legend {
  margin-bottom: var(--space-sm);
  padding: 0;
}

.finish-chip {
  justify-self: start;
  margin: 0;
  padding: var(--space-sm) var(--space-lg);
  border: 1px solid var(--accent);
  border-radius: var(--radius-sm);
  color: var(--on-accent);
  background: var(--accent);
  font-weight: var(--weight-strong);
}

.segmented {
  display: inline-flex;
  flex-wrap: wrap;
  justify-self: start;
  padding: var(--space-xxs);
  border: 1px solid var(--control-border);
  border-radius: var(--radius-md);
  gap: var(--space-xxs);
}

.segmented label {
  display: inline-flex;
  min-height: 2.5rem;
  align-items: center;
  gap: var(--space-xs);
  padding: var(--space-xxs) var(--space-md);
  border-radius: var(--radius-sm);
  font-weight: var(--weight-regular);
  cursor: pointer;
}

.segmented label:has(input:checked) {
  color: var(--on-accent);
  background: var(--accent);
  font-weight: var(--weight-strong);
}

.segmented input {
  margin: 0;
  accent-color: var(--text-strong);
}

.segmented label:has(input:focus-visible) {
  outline: var(--focus-width) solid var(--focus);
  outline-offset: var(--focus-offset);
}

.segmented input:focus-visible {
  outline: none;
}
</style>
