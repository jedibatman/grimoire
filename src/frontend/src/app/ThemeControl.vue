<script setup lang="ts">
import { setThemePreference, themePreference, themePreferences, type ThemePreference } from '@/shared/theme'

const labels: Readonly<Record<ThemePreference, string>> = {
  system: 'System',
  light: 'Light',
  dark: 'Dark',
}
</script>

<!-- A native radio group: arrow keys move the choice, and the checked radio is the current one. -->
<template>
  <fieldset class="theme-control">
    <legend class="visually-hidden">
      Theme
    </legend>
    <label
      v-for="preference in themePreferences"
      :key="preference"
      class="theme-option"
    >
      <input
        type="radio"
        name="grimoire-theme"
        :value="preference"
        :checked="themePreference === preference"
        @change="setThemePreference(preference)"
      >
      <span>{{ labels[preference] }}</span>
    </label>
  </fieldset>
</template>

<style scoped>
.theme-control {
  display: inline-flex;
  margin: 0;
  padding: 0.2rem;
  border: 1px solid var(--control-border);
  border-radius: 0.55rem;
  gap: 0.2rem;
}

.theme-option {
  display: inline-flex;
  min-height: 2.5rem;
  align-items: center;
  gap: 0.35rem;
  padding: 0.25rem 0.55rem;
  border-radius: 0.4rem;
  font-size: 0.9rem;
  cursor: pointer;
}

.theme-option:has(input:checked) {
  color: var(--on-accent);
  background: var(--accent);
  font-weight: 700;
}

.theme-option input {
  margin: 0;
  accent-color: var(--text-strong);
}

/*
 * The checked option is filled with the accent color, so a ring drawn on its radio would sit on
 * the accent, where the focus color has too little contrast. The label draws the ring instead,
 * outside its own edge, where it sits on the header background like every other control's ring.
 */
.theme-option:has(input:focus-visible) {
  outline: 0.2rem solid var(--focus);
  outline-offset: 0.2rem;
}

.theme-option input:focus-visible {
  outline: none;
}
</style>
