import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { createApp } from 'vue'

import AppShell from '@/app/AppShell.vue'
import { appRouter } from '@/app/router'
import '@/app/styles.css'

const app = createApp(AppShell)
// Catalog failures are data outcomes with an in-page Retry action, so the query layer never retries.
const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })

app.use(appRouter)
app.use(VueQueryPlugin, { queryClient })
app.mount('#app')
