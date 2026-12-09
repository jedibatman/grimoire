<script lang="ts">
import { defineComponent, h } from 'vue'

import { highlightParts } from './searchHighlight'

/**
 * A field's text with each match of the search in a mark. A render function, so no template
 * whitespace lands between the runs; every run is a text node, which Vue escapes.
 */
export default defineComponent({
  name: 'HighlightedText',
  props: {
    text: { type: String, required: true },
    query: { type: String, required: true },
  },
  setup(props) {
    return () =>
      highlightParts(props.text, props.query).map((part) =>
        part.match ? h('mark', { class: 'search-match' }, part.text) : part.text,
      )
  },
})
</script>

<!-- The filled-button pair: the accent is 6.30:1 (light) and 8.46:1 (dark) against the surface, and
     the text on it 6.30:1 and 9.26:1. -->
<style scoped>
.search-match {
  border-radius: var(--radius-sm);
  color: var(--on-accent);
  background: var(--accent);
}

@media (forced-colors: active) {
  .search-match {
    forced-color-adjust: none;
    background: Mark;
    color: MarkText;
  }
}
</style>
