import type { RouteRecordRaw } from 'vue-router'

/**
 * The lazy glossary routes. The app router imports this module statically, so it is part of the
 * initial bundle: it holds only route records with `import()` components, never a static value
 * import or re-export, so every other glossary module stays in the lazy `glossary` group. The URL
 * holds the list's search text, kind, and engine status. The server authorizes every call.
 */
export const glossaryRoutes: RouteRecordRaw[] = [
  {
    path: '/glossary',
    name: 'glossary',
    component: () => import('./GlossaryListView.vue'),
    meta: { title: 'Glossary', requiresSession: true },
  },
  {
    path: '/glossary/:id',
    name: 'glossary-mechanic',
    component: () => import('./GlossaryDetailView.vue'),
    meta: { title: 'Glossary', requiresSession: true },
  },
]
