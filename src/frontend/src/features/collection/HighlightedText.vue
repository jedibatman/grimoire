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

<style scoped>
.search-match {
  border-radius: var(--radius-sm);
  color: inherit;
  background: var(--surface-raised);
  font-weight: var(--weight-strong);
}
</style>
