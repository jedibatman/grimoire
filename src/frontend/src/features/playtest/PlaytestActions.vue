<script setup lang="ts">
import { computed, nextTick, reactive, useTemplateRef, watch } from 'vue'

import type { PlaytestActionInput, PlaytestAttackRow, PlaytestBlockRow, PlaytestChoices, PlaytestLegalAction, PlaytestSession } from '@/api'
import { announce } from '@/shared/announcer'

import {
  actionChoices,
  actionLabel,
  cardCountMessage,
  choiceControl,
  choiceLegend,
  combatRowGroups,
  isChoiceKey,
  listWords,
  noChoiceLabel,
  optionLabel,
  publishedNumbers,
  shownOptions,
  unsupportedChoiceMessage,
} from './presentation'

const props = defineProps<{
  session: PlaytestSession
  pending: boolean
}>()

const emit = defineEmits<{ act: [action: PlaytestLegalAction, choices: PlaytestChoices] }>()

/**
 * What the owner picked so far, by action and input key: an option id, or the typed X value. A
 * combat declaration keeps one pick per creature, under `rowKey`; a card checkbox keeps `'on'`
 * under `cardKey` while it is checked.
 */
const picked = reactive<Record<string, Record<string, string>>>({})
const errors = reactive<Record<string, string>>({})

// A new state is a new set of legal actions: picks made for the old one are dropped.
watch(
  () => props.session.stateHash,
  () => {
    for (const key of Object.keys(picked)) {
      Reflect.deleteProperty(picked, key)
    }
    for (const key of Object.keys(errors)) {
      Reflect.deleteProperty(errors, key)
    }
  },
)

interface ActionRow {
  action: PlaytestLegalAction
  domId: string
  label: string
  inputs: PlaytestActionInput[]
  blocked: boolean
}

const rows = computed<ActionRow[]>(() =>
  props.session.legalActions.map((action, index) => {
    const { inputs, blocked } = actionChoices(action)
    return {
      action,
      domId: `playtest-action-${String(index)}`,
      label: actionLabel(action, props.session),
      inputs,
      blocked,
    }
  }),
)

const root = useTemplateRef<HTMLElement>('root')

function pickFor(actionId: string): Record<string, string> {
  picked[actionId] ??= {}
  return picked[actionId]
}

function setPick(actionId: string, key: string, value: string): void {
  pickFor(actionId)[key] = value
  Reflect.deleteProperty(errors, actionId)
}

/** The pick key of one creature's row in a combat declaration. */
function rowKey(input: PlaytestActionInput, creatureId: string): string {
  return `${input.key}:${creatureId}`
}

/** The pick key of one card's checkbox in a bottom-of-hand choice. */
function cardKey(input: PlaytestActionInput, optionId: string): string {
  return `${input.key}:${optionId}`
}

/** The choices to send, or an error naming the first missing or unpublished value. */
function resolve(row: ActionRow): { choices: PlaytestChoices } | { error: string; key: string } {
  const choices: PlaytestChoices = {}
  const values = picked[row.action.id] ?? {}
  for (const input of row.inputs) {
    if (!isChoiceKey(input.choice)) {
      continue
    }
    if (choiceControl(input) === 'rows') {
      // One row at most per creature, by construction; declaring none sends nothing.
      const rows: (PlaytestAttackRow | PlaytestBlockRow)[] = []
      for (const group of combatRowGroups(input, props.session)) {
        const chosen = group.rows.find((candidate) => candidate.optionId === values[rowKey(input, group.creatureId)])
        const option = chosen === undefined ? undefined : input.options.find((candidate) => candidate.id === chosen.optionId)
        if (option !== undefined) {
          rows.push(option.value as unknown as PlaytestAttackRow | PlaytestBlockRow)
        }
      }
      if (rows.length > 0) {
        choices[input.choice] = rows
      }
      continue
    }
    if (choiceControl(input) === 'cards') {
      // Exactly the owed count of distinct published cards; the engine sets min and max to it.
      const owed = input.min ?? input.max ?? 0
      const cards = input.options.filter((option) => values[cardKey(input, option.id)] === 'on').map((option) => option.value as unknown)
      if (cards.length !== owed || !cards.every((value): value is string => typeof value === 'string')) {
        return { error: cardCountMessage(owed), key: input.key }
      }
      choices[input.choice] = cards
      continue
    }
    const raw = values[input.key] ?? ''
    if (choiceControl(input) === 'number') {
      const allowed = publishedNumbers(input)
      if (raw.trim() === '') {
        if (input.required) {
          return { error: `Choose a value for X: ${listWords(allowed)}.`, key: input.key }
        }
        continue
      }
      const value = Number(raw)
      if (!Number.isInteger(value) || !allowed.includes(value)) {
        return { error: `X must be one of the published values: ${listWords(allowed)}.`, key: input.key }
      }
      choices[input.choice] = value
      continue
    }
    const option = input.options.find((candidate) => candidate.id === raw)
    if (option === undefined) {
      if (input.required) {
        return { error: `Choose a ${choiceLegend(input).toLowerCase()}.`, key: input.key }
      }
      continue
    }
    const value = option.value as unknown
    if (typeof value === 'string' || typeof value === 'boolean' || typeof value === 'number') {
      choices[input.choice] = value
    }
  }
  return { choices }
}

async function submit(row: ActionRow): Promise<void> {
  if (props.pending || row.blocked) {
    return
  }
  const resolved = resolve(row)
  if ('error' in resolved) {
    errors[row.action.id] = resolved.error
    void announce(resolved.error)
    await nextTick()
    root.value?.querySelector<HTMLElement>(`[data-input="${row.domId}-${resolved.key}"]`)?.focus()
    return
  }
  emit('act', row.action, resolved.choices)
}

/** Space-separated ids for `aria-describedby`, skipping absent ones. */
function describedBy(...ids: (string | null)[]): string {
  return ids.filter((id): id is string => id !== null).join(' ')
}

function inputId(row: ActionRow, input: PlaytestActionInput, suffix = ''): string {
  return `${row.domId}-${input.key}${suffix}`
}

function numberBounds(input: PlaytestActionInput): { min: number | undefined; max: number | undefined } {
  const values = publishedNumbers(input)
  return {
    min: values[0] ?? input.min ?? undefined,
    max: values.at(-1) ?? input.max ?? undefined,
  }
}
</script>

<template>
  <div
    ref="root"
    class="playtest-actions"
  >
    <p
      v-if="rows.length === 0"
      class="field-hint"
    >
      You have no legal action right now.
    </p>
    <ul
      v-else
      class="action-list"
      aria-label="Legal actions"
    >
      <li
        v-for="row in rows"
        :key="row.action.id"
        :data-action-id="row.action.id"
        :data-action-type="row.action.type"
      >
        <template v-if="row.blocked">
          <button
            type="button"
            class="button button-secondary"
            disabled
            :aria-describedby="`${row.domId}-blocked`"
          >
            {{ row.label }}
          </button>
          <p
            :id="`${row.domId}-blocked`"
            class="field-hint"
          >
            {{ unsupportedChoiceMessage }}
          </p>
        </template>

        <button
          v-else-if="row.inputs.length === 0"
          type="button"
          class="button"
          :aria-disabled="pending ? 'true' : undefined"
          @click="submit(row)"
        >
          {{ row.label }}
        </button>

        <form
          v-else
          class="action-form"
          novalidate
          @submit.prevent="submit(row)"
        >
          <fieldset
            v-for="input in row.inputs"
            :key="input.key"
            class="choice"
            :aria-describedby="errors[row.action.id] ? `${row.domId}-error` : undefined"
          >
            <legend>{{ choiceLegend(input) }} for {{ row.label }}{{ input.required ? '' : ' (optional)' }}</legend>

            <div
              v-if="choiceControl(input) === 'radio'"
              class="choice-options"
            >
              <label
                v-if="noChoiceLabel(input) !== null"
                class="choice-option"
              >
                <input
                  type="radio"
                  :name="inputId(row, input)"
                  value=""
                  :checked="(picked[row.action.id]?.[input.key] ?? '') === ''"
                  :disabled="pending"
                  :data-input="inputId(row, input)"
                  @change="setPick(row.action.id, input.key, '')"
                >
                <span>{{ noChoiceLabel(input) }}</span>
              </label>
              <label
                v-for="(option, index) in shownOptions(input)"
                :key="option.id"
                class="choice-option"
              >
                <input
                  type="radio"
                  :name="inputId(row, input)"
                  :value="option.id"
                  :checked="picked[row.action.id]?.[input.key] === option.id"
                  :disabled="pending"
                  :data-input="index === 0 && noChoiceLabel(input) === null ? inputId(row, input) : undefined"
                  @change="setPick(row.action.id, input.key, option.id)"
                >
                <span>{{ optionLabel(input, option, session) }}</span>
              </label>
            </div>

            <div
              v-else-if="choiceControl(input) === 'rows'"
              class="choice-rows"
            >
              <fieldset
                v-for="(group, groupIndex) in combatRowGroups(input, session)"
                :key="group.creatureId"
                class="choice"
              >
                <legend>{{ group.legend }}</legend>
                <div class="choice-options">
                  <label class="choice-option">
                    <input
                      type="radio"
                      :name="inputId(row, input, `-${String(groupIndex)}`)"
                      value=""
                      :checked="(picked[row.action.id]?.[rowKey(input, group.creatureId)] ?? '') === ''"
                      :disabled="pending"
                      :data-input="groupIndex === 0 ? inputId(row, input) : undefined"
                      @change="setPick(row.action.id, rowKey(input, group.creatureId), '')"
                    >
                    <span>{{ group.noneLabel }}</span>
                  </label>
                  <label
                    v-for="choice in group.rows"
                    :key="choice.optionId"
                    class="choice-option"
                  >
                    <input
                      type="radio"
                      :name="inputId(row, input, `-${String(groupIndex)}`)"
                      :value="choice.optionId"
                      :checked="picked[row.action.id]?.[rowKey(input, group.creatureId)] === choice.optionId"
                      :disabled="pending"
                      @change="setPick(row.action.id, rowKey(input, group.creatureId), choice.optionId)"
                    >
                    <span>{{ choice.label }}</span>
                  </label>
                </div>
              </fieldset>
            </div>

            <div
              v-else-if="choiceControl(input) === 'cards'"
              class="choice-options"
            >
              <label
                v-for="(option, index) in input.options"
                :key="option.id"
                class="choice-option"
              >
                <input
                  type="checkbox"
                  :name="inputId(row, input)"
                  :value="option.id"
                  :checked="picked[row.action.id]?.[cardKey(input, option.id)] === 'on'"
                  :disabled="pending"
                  :data-input="index === 0 ? inputId(row, input) : undefined"
                  @change="setPick(row.action.id, cardKey(input, option.id), ($event.target as HTMLInputElement).checked ? 'on' : '')"
                >
                <span>{{ optionLabel(input, option, session) }}</span>
              </label>
            </div>

            <div
              v-else-if="choiceControl(input) === 'select'"
              class="field choice-field"
            >
              <label :for="inputId(row, input)">{{ choiceLegend(input) }} for {{ row.label }}</label>
              <select
                :id="inputId(row, input)"
                :data-input="inputId(row, input)"
                :value="picked[row.action.id]?.[input.key] ?? ''"
                :disabled="pending"
                :aria-invalid="errors[row.action.id] ? 'true' : undefined"
                :aria-describedby="errors[row.action.id] ? `${row.domId}-error` : undefined"
                @change="setPick(row.action.id, input.key, ($event.target as HTMLSelectElement).value)"
              >
                <option value="">
                  Choose…
                </option>
                <option
                  v-for="option in input.options"
                  :key="option.id"
                  :value="option.id"
                >
                  {{ optionLabel(input, option, session) }}
                </option>
              </select>
            </div>

            <div
              v-else
              class="field choice-field"
            >
              <label :for="inputId(row, input)">{{ choiceLegend(input) }} for {{ row.label }}</label>
              <input
                :id="inputId(row, input)"
                :data-input="inputId(row, input)"
                type="number"
                inputmode="numeric"
                step="1"
                :min="numberBounds(input).min"
                :max="numberBounds(input).max"
                :value="picked[row.action.id]?.[input.key] ?? ''"
                :disabled="pending"
                :aria-invalid="errors[row.action.id] ? 'true' : undefined"
                :aria-describedby="describedBy(inputId(row, input, '-hint'), errors[row.action.id] ? `${row.domId}-error` : null)"
                @input="setPick(row.action.id, input.key, ($event.target as HTMLInputElement).value)"
              >
              <p
                :id="inputId(row, input, '-hint')"
                class="field-hint"
              >
                Published values: {{ listWords(publishedNumbers(input)) }}.
              </p>
            </div>
          </fieldset>
          <p
            v-if="errors[row.action.id]"
            :id="`${row.domId}-error`"
            class="field-error"
          >
            {{ errors[row.action.id] }}
          </p>
          <button
            type="submit"
            class="button"
            :aria-disabled="pending ? 'true' : undefined"
          >
            {{ row.label }}
          </button>
        </form>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.action-list {
  display: grid;
  gap: 0.75rem;
  margin: 0.75rem 0 0;
  padding: 0;
  list-style: none;
}

.action-list > li {
  min-width: 0;
}

.action-list .button {
  max-width: 100%;
  overflow-wrap: anywhere;
  text-align: start;
}

.action-form {
  display: grid;
  gap: 0.75rem;
  padding: 0.75rem;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
}

.choice {
  min-width: 0;
  margin: 0;
  padding: 0;
  border: 0;
}

.choice legend {
  padding: 0;
  font-weight: 650;
  overflow-wrap: anywhere;
}

.choice-options {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem 1.25rem;
  margin-top: 0.5rem;
}

.choice-option {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
  min-height: 2.75rem;
}

.choice-option input {
  width: 1.15rem;
  height: 1.15rem;
}

.choice-field {
  /* The column holds the select to the form's width; without it the track grows to the
     widest option label, which in a wide fallback font overflows a 390-pixel viewport. */
  grid-template-columns: minmax(0, 1fr);
  margin-top: 0.5rem;
}

.choice-rows {
  display: grid;
  gap: 0.75rem;
  margin-top: 0.5rem;
}

.choice-rows legend {
  font-weight: 600;
}

.choice-field input[type="number"] {
  max-width: 10rem;
  min-height: 2.75rem;
  padding: 0.6rem 0.8rem;
  border: 1px solid var(--control-border);
  border-radius: 0.45rem;
  color: var(--text-strong);
  background: var(--surface-sunken);
  font: inherit;
}
</style>
